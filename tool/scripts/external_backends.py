"""Adapt locally imported Python parsers to SkyVEx's existing backend registry."""
import ast
from contextlib import contextmanager
from importlib.machinery import SourceFileLoader
from importlib.util import module_from_spec, spec_from_file_location
from pathlib import Path
import inspect
import os
import sys

import backends


def discover_backends(directory):
    """List supported Python entry points without running module code."""
    catalog = {"terrain": [], "model": []}
    if not directory:
        return catalog
    root = Path(directory).resolve()
    entries = {
        "terrain": {"parse_to_obj_data", "parse_meshes_to_obj_data", "parse_and_split"},
        "model": {"parse_mesh_file", "parse_mesh"},
    }
    for folder, subfolders, files in os.walk(root, onerror=lambda error: print(error, file=sys.stderr)):
        parent = Path(folder)
        subfolders[:] = sorted(name for name in subfolders
                               if not name.startswith(".") and name != "__pycache__"
                               and (parent / name).resolve() == parent / name)
        for filename in sorted(files):
            path = parent / filename
            if path.suffix.lower() != ".py" or not path.is_file() or path.is_symlink():
                continue
            relative = path.relative_to(root).as_posix()
            try:
                nodes = ast.parse(path.read_bytes(), filename=str(path)).body
            except (OSError, SyntaxError, ValueError) as error:
                print(f"跳过解析脚本 {relative} · {error}", file=sys.stderr)
                continue
            functions = {node.name for node in nodes if isinstance(node, ast.FunctionDef)}
            level_meshes = any(
                isinstance(node, ast.ClassDef) and node.name == "LevelMeshes"
                and any(isinstance(method, ast.FunctionDef) and method.name == "from_file_buffer"
                        for method in node.body)
                for node in nodes
            )
            for kind, names in entries.items():
                if names & functions or (kind == "terrain" and level_meshes):
                    catalog[kind].append(dict(name=f"external-{kind}:{relative}", description=str(path),
                                              displayName=relative, available=True))
    return catalog


def load_directory_backend(directory, name, kind):
    if not directory:
        raise ValueError("解析模块目录未设置")
    root = Path(directory).resolve()
    relative = name[len(f"external-{kind}:"):]
    path = (root / relative).resolve()
    if root not in path.parents or path.relative_to(root).as_posix() != relative:
        raise ValueError(f"解析模块路径无效 · {relative}")
    if not path.is_file():
        raise ValueError(f"找不到解析模块 · {relative}，请在设置中刷新模块")
    backend = load_backend(path, kind)
    backend.name = name
    return backend


@contextmanager
def module_directory(path):
    sys.path.insert(0, str(path.parent))
    try:
        yield
    finally:
        sys.path.remove(str(path.parent))


def _accepts_file(function):
    if not callable(function):
        return False
    try:
        inspect.signature(function).bind("resource")
    except (TypeError, ValueError):
        return False
    return True


def load_backend(filename, kind):
    path = Path(filename).resolve(strict=True)
    if path.suffix.lower() != ".py" or not path.is_file():
        raise ValueError("请选择 Python 解析入口（.py）")
    name = f"external-{kind}"
    module_name = f"_skyvex_{kind}"
    spec = spec_from_file_location(module_name, path, loader=SourceFileLoader(module_name, str(path)))
    module = module_from_spec(spec)
    sys.modules[spec.name] = module
    with module_directory(path):
        # A replacement entry should take effect even if its timestamp and size match the old file.
        exec(compile(path.read_bytes(), str(path), "exec"), module.__dict__)

    if kind == "terrain":
        parse = getattr(module, "parse_to_obj_data", None) or getattr(module, "parse_meshes_to_obj_data", None)
        if _accepts_file(parse):
            backend = TerrainScript(parse)
        elif callable(getattr(getattr(module, "LevelMeshes", None), "from_file_buffer", None)):
            backend = backends.PurePythonMeshesBackend(module)
        elif callable(getattr(module, "parse_and_split", None)):
            backend = backends.BstBakeMeshesBackend(module.parse_and_split)
        else:
            raise ValueError("未找到兼容的地形入口：parse_to_obj_data、parse_meshes_to_obj_data、LevelMeshes 或 parse_and_split")
        entry = backend.parse_to_obj_data
        def parse_terrain(filepath):
            with module_directory(path):
                return entry(filepath)
        backend.parse_to_obj_data = parse_terrain
    elif kind == "model":
        parse = getattr(module, "parse_mesh_file", None) or getattr(module, "parse_mesh", None)
        if not _accepts_file(parse):
            raise ValueError("未找到兼容的模型入口：parse_mesh_file(path) 或 parse_mesh(path)")
        backend = ModelScript(path, parse)
    else:
        raise ValueError("未知解析模块类型")

    backend.name = name
    backend.description = f"外部脚本 · {path.name}"
    if not backend.is_available():
        raise ValueError(f"解析组件依赖不可用: {path.name}")
    return backend


class TerrainScript(backends.MeshesBackend):
    def __init__(self, parse):
        self.parse = parse

    def is_available(self):
        return True

    def parse_to_obj_data(self, filepath):
        vertices, faces, colors, materials = self.parse(filepath)
        return vertices, faces, colors or [], materials or []


class ModelScript(backends.MeshBackend):
    def __init__(self, path, parse):
        self.path = path
        self.parse = parse

    def is_available(self):
        return True

    def parse_mesh_file(self, filepath):
        with module_directory(self.path):
            result = self.parse(filepath)
        if isinstance(result, dict):
            return result["vertices"], result.get("uvs") or [], result["faces"]
        vertices, uvs, faces = result
        return vertices, uvs or [], faces
