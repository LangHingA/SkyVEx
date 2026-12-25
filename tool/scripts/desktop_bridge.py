"""JSON process boundary for the Avalonia desktop client."""
import contextlib
import json
import os
from pathlib import Path, PurePosixPath, PureWindowsPath
import shutil
import stat
import sys
import traceback
from zipfile import ZipFile


def modules():
    import backends
    return {
        "terrain": [dict(name=k, description=v.description, available=v.is_available())
                    for k, v in backends.get_meshes_backends().items()],
        "model": [dict(name=k, description=v.description, available=v.is_available())
                  for k, v in backends.get_mesh_backends().items()],
    }


def probe_parser(request):
    from external_backends import load_backend
    backend = load_backend(request["path"], request["kind"])
    return dict(name=backend.name, description=backend.description, available=True)


def scan(request):
    root = Path(request["path"]).resolve(strict=True)
    if not root.is_dir():
        raise ValueError("请选择有效的资源目录")
    candidates = [root / "data" / "assets", root / "assets", root]
    assets = next(p for p in candidates if p.is_dir())
    items = []
    inspected_files = 0
    json_files = 0
    for folder, _, files in os.walk(assets, onerror=lambda error: print(error, file=sys.stderr)):
        names = {name.lower() for name in files}
        for name in sorted(files):
            inspected_files += 1
            path = Path(folder) / name
            suffix = path.suffix.lower()
            json_files += suffix == ".json"
            category = {".meshes": 0, ".mesh": 1, ".ktx": 2}.get(suffix)
            level_only = name.lower() == "objects.level.bin" and "bstbaked.meshes" not in names
            if level_only:
                items.append(dict(name=path.parent.name, file=name, path=str(path), category=0, subsong=0))
                continue
            if name.lower().endswith(".streams.bank"):
                import audio_export
                count = audio_export.subsong_count(str(path))
                for index in range(1, count + 1):
                    items.append(dict(name=f"{name[:-13]} #{index:03d}", file=name,
                                      path=str(path), category=3, subsong=index))
                if count == 0:
                    print(f"无法读取音频条目: {path}", file=sys.stderr)
            elif category is not None:
                # A map is represented by its baked terrain, with its level beside it.
                display = path.parent.name if name.lower() == "bstbaked.meshes" else path.stem
                items.append(dict(name=display, file=name, path=str(path), category=category, subsong=0))
    mesh_dirs = sorted({str(Path(a["path"]).parent) for a in items if a["category"] == 1})
    image_dirs = sorted({str(Path(a["path"]).parent) for a in items if a["category"] == 2})
    diagnostic = None
    if not items:
        diagnostic = (f"扫描了 {inspected_files} 个文件，未发现可提取的原始资源。"
                      f"目录中有 {json_files} 个 JSON 文件。提取需要 .meshes、.mesh、.ktx 或 .streams.bank 原文件。")
        print(f"扫描目录: {assets}\n{diagnostic}")
    return dict(items=sorted(items, key=lambda a: (a["category"], a["path"], a["subsong"])),
                meshDirs=mesh_dirs, imageDirs=image_dirs, diagnostic=diagnostic, root=str(assets))


def engine(request, required):
    import exporter
    import backends
    for kind, registry, register in (
        ("terrain", backends.get_meshes_backends, backends.register_meshes_backend),
        ("model", backends.get_mesh_backends, backends.register_mesh_backend),
    ):
        key = kind + "Backend"
        name = request.get(key)
        if key not in required or not name:
            continue
        if name == f"external-{kind}":
            from external_backends import load_backend
            filename = request.get(kind + "Script")
            if not filename:
                raise ValueError("请先在设置中导入解析脚本")
            register(load_backend(filename, kind))
        elif kind == "model" and name == "mesh_parser_csharp":
            from native_mesh_backend import NativeMeshBackend
            register(request["_sessions"].enter_context(NativeMeshBackend(request["meshWorker"])))
        available = registry()
        if name not in available or not available[name].is_available():
            raise ValueError(f"解析模块不可用: {name}")
    exporter._init_backends(request.get("terrainBackend"), request.get("modelBackend"))
    return exporter


def scan_archive(request):
    source = Path(request["path"])
    destination = Path(request["work"])
    destination.mkdir(parents=True, exist_ok=False)
    with ZipFile(source) as archive:
        entries = []
        seen = set()
        for entry in archive.infolist():
            name = entry.filename.replace("\\", "/")
            path = PurePosixPath(name)
            filename = path.name.lower()
            if entry.is_dir() or not (filename.endswith((".mesh", ".meshes", ".ktx", ".streams.bank"))
                                      or filename == "objects.level.bin"):
                continue
            if (path.is_absolute() or ".." in path.parts
                    or any(":" in part or part.endswith((" ", ".")) or PureWindowsPath(part).is_reserved()
                           for part in path.parts)
                    or stat.S_ISLNK(entry.external_attr >> 16)):
                raise ValueError(f"压缩包中存在不安全的资源路径: {entry.filename!r}")
            key = path.as_posix().casefold()
            if key in seen:
                raise ValueError(f"压缩包中有重复资源路径: {entry.filename!r}")
            seen.add(key)
            entries.append((entry, path))
        if not entries:
            raise ValueError("压缩包内没有可识别的模型、地形、关卡定义、纹理或音频文件")
        if sum(entry.file_size for entry, _ in entries) > shutil.disk_usage(destination).free:
            raise OSError("临时目录所在磁盘空间不足，无法解包资源")
        print(f"从 {source.name} 解包 {len(entries)} 个资源文件…")
        for index, (entry, path) in enumerate(entries, 1):
            output = destination.joinpath(*path.parts)
            output.parent.mkdir(parents=True, exist_ok=True)
            with archive.open(entry) as original, output.open("xb") as extracted:
                shutil.copyfileobj(original, extracted, 1024 * 1024)
            if index % 256 == 0 or index == len(entries):
                print(f"已解包 {index}/{len(entries)} 个资源文件")
    catalog = scan({"path": str(destination)})
    if not catalog["items"]:
        raise ValueError(catalog["diagnostic"])
    return catalog


def scan_marker_classes(request):
    import bintojson
    from exporter import _find_map_files, collect_instances

    classes = set()
    scanned = 0
    failed = 0
    for folder in request["mapFolders"]:
        level, _ = _find_map_files(folder)
        if not level or Path(level).name.lower() != "objects.level.bin":
            continue
        try:
            data = bintojson.parse_bin(level)
            _, markers = collect_instances(data.get("BSTNodes", {}))
            classes.update(marker["cls"] for marker in markers)
            scanned += 1
        except Exception as error:
            failed += 1
            print(f"[WARN] 标记扫描失败: {level} · {error}")
    if not scanned and failed:
        raise ValueError("所有关卡定义均解析失败，详见输出日志")
    return dict(classes=sorted(classes, key=str.casefold), scanned=scanned, failed=failed)


def geometry(request):
    item = request["asset"]
    if item["file"].lower() == "objects.level.bin":
        raise ValueError("此关卡只有场景定义，可导出模型实例和标记。地形预览需要对应的 .meshes 文件。")
    exp = engine(request, {"terrainBackend"} if item["category"] == 0 else {"modelBackend"})
    if item["category"] == 0:
        vertices, faces, colors, _ = exp.parse_meshes_to_obj_data(item["path"])
    else:
        vertices, _, faces = exp.parse_mesh_file(item["path"])
        colors = []
    if not vertices or not faces:
        raise ValueError("解析结果为空，请检查文件格式和解析模块")
    return vertices, faces, colors


def preview(request):
    item = request["asset"]
    work = Path(request["work"])
    work.mkdir(parents=True, exist_ok=True)
    if item["category"] < 2:
        vertices, faces, colors = geometry(request)
        result = dict(vertices=[vertex[:3] for vertex in vertices],
                      faces=[[int(index) for index in face] for face in faces],
                      colors=[color[:3] for color in colors] if len(colors) == len(vertices) else [],
                      vertexCount=len(vertices), faceCount=len(faces))
        target = work / "geometry.json"
        target.write_text(json.dumps(result, allow_nan=False), encoding="utf-8")
        return dict(path=str(target), kind="geometry")
    if item["category"] == 2:
        exp = engine(request, set())
        target = work / "preview.png"
        if not exp._decode_ktx(item["path"], str(target)):
            raise ValueError("纹理解码失败，请检查 Pillow、texture2ddecoder 及 KTX 格式")
        return dict(path=str(target), kind="image")
    import audio_export
    target = work / "preview.wav"
    if not audio_export.decode_subsong(item["path"], item["subsong"], str(target)):
        raise ValueError("音频解码失败，请检查 vgmstream 及资源文件")
    return dict(path=str(target), kind="audio")


def export(request):
    item = request["asset"]
    work = Path(request["work"])
    work.mkdir(parents=True, exist_ok=True)
    name = ''.join(c if c.isalnum() or c in '-_.' else '_' for c in item["name"]).strip('.') or 'asset'
    source = Path(item["path"])
    is_map = item["category"] == 0 and source.name.lower() in {"bstbaked.meshes", "objects.level.bin"} and any(
        entry.is_file() and entry.name.lower() == "objects.level.bin" for entry in source.parent.iterdir())
    if is_map:
        required = {"modelBackend"}
        if source.suffix.lower() == ".meshes":
            required.add("terrainBackend")
        exp = engine(request, required)
        log = {}
        mesh_dirs = request.get("meshDirs", [])
        ok = exp.export_single_map(str(Path(item["path"]).parent), mesh_dirs[0] if mesh_dirs else "",
                                   str(work), request.get("markers", False), request.get("markerClasses"), log,
                                   image_dirs=request.get("imageDirs", []) if request.get("textures") else None,
                                   mesh_folders=mesh_dirs[1:])
        if not ok or not any(log.get(key, 0) for key in ("terrain_tris", "models_instances", "markers_count")):
            raise ValueError(log.get("error", "地图未产生可导出的几何数据"))
        print(f"地图导出: {log.get('terrain_verts', 0)} 顶点, "
              f"{log.get('terrain_tris', 0)} 面, {log.get('models_instances', 0)} 个模型实例, "
              f"{log.get('textures_count', 0)} 张纹理, {log.get('markers_count', 0)} 个标记")
        if log.get("models_missing", 0) or log.get("models_empty", 0):
            print(f"[WARN] 模型缺失 {log.get('models_missing', 0)} 个，"
                  f"无法解析 {log.get('models_empty', 0)} 个")
        if not request.get("materials", True):
            strip_materials(work)
    elif item["category"] < 2:
        exp = engine(request, {"terrainBackend"} if item["category"] == 0 else {"modelBackend"})
        if item["category"] == 0:
            vertices, faces, _, _ = exp.parse_meshes_to_obj_data(item["path"])
            uvs = []
        else:
            vertices, uvs, faces = exp.parse_mesh_file(item["path"])
        if not vertices or not faces:
            raise ValueError("没有可导出的模型几何数据")
        scene = exp.ObjScene(name)
        scene.add_material("model", (.75, .73, .68))
        scene.add_object(name, "model", vertices, faces, uvs)
        scene.write(str(work / f"{name}.obj"), str(work / f"{name}.mtl"))
        if not request.get("materials", True):
            strip_materials(work)
    elif item["category"] == 2:
        exp = engine(request, set())
        if not exp._decode_ktx(item["path"], str(work / f"{name}.png")):
            raise ValueError("纹理解码失败")
    else:
        import audio_export
        if not audio_export.decode_subsong(item["path"], item["subsong"], str(work / f"{name}.wav")):
            raise ValueError("音频解码失败")
    return dict(files=[str(p.relative_to(work)) for p in work.rglob('*') if p.is_file()])


def strip_materials(folder):
    for obj in folder.rglob('*.obj'):
        temporary = obj.with_suffix('.obj.tmp')
        with obj.open(encoding='utf-8') as source, temporary.open('w', encoding='utf-8') as target:
            for line in source:
                if not line.startswith(('mtllib ', 'usemtl ')):
                    target.write(line)
        temporary.replace(obj)
    for material in folder.rglob('*.mtl'):
        material.unlink()


def main():
    request = json.load(sys.stdin)
    with contextlib.redirect_stdout(sys.stderr), contextlib.ExitStack() as sessions:
        request["_sessions"] = sessions
        result = {"modules": modules, "probeParser": lambda: probe_parser(request), "scan": lambda: scan(request),
                  "scanArchive": lambda: scan_archive(request),
                  "scanMarkerClasses": lambda: scan_marker_classes(request),
                  "preview": lambda: preview(request), "export": lambda: export(request)}[request["command"]]()
    json.dump(result, sys.stdout, ensure_ascii=False, allow_nan=False)


if __name__ == '__main__':
    try:
        main()
    except Exception:
        traceback.print_exc(file=sys.stderr)
        sys.exit(1)
