"""JSON process boundary for the Avalonia desktop client."""
import contextlib
import json
import math
import os
from pathlib import Path, PurePosixPath, PureWindowsPath
import shutil
import stat
import subprocess
import sys
import traceback
from zipfile import ZipFile


# The desktop bridge handles one request per process.
_english = False


def text(chinese, english):
    return english if _english else chinese


def modules(request):
    import backends
    from external_backends import discover_backends
    external = discover_backends(request.get("parserDirectory"))
    return {
        "terrain": [dict(name=k, description=v.description, available=v.is_available())
                    for k, v in backends.get_meshes_backends().items()] + external["terrain"],
        "model": [dict(name=k, description=v.description, available=v.is_available())
                  for k, v in backends.get_mesh_backends().items()] + external["model"],
    }


def probe_parser(request):
    from external_backends import load_backend
    backend = load_backend(request["path"], request["kind"])
    return dict(name=backend.name, description=backend.description, available=True)


def test_parser(request):
    import backends
    kind = request["kind"]
    key = {"terrain": "terrainBackend", "model": "modelBackend"}[kind]
    if not request.get(key):
        raise ValueError(text("未选择解析模块", "No parser selected"))
    engine(request, {key})
    registry = backends.get_meshes_backends if kind == "terrain" else backends.get_mesh_backends
    backend = registry()[request[key]]
    asset = request.get("asset")
    if asset is None:
        return dict(vertexCount=None, faceCount=None)
    if kind == "terrain":
        vertices, faces, _, _ = backend.parse_to_obj_data(asset["path"])
    else:
        vertices, _, faces = backend.parse_mesh_file(asset["path"])
    if not len(vertices) or not len(faces):
        raise ValueError(text(f"模块未从样本 {asset['file']} 解析出网格", f"No mesh parsed from {asset['file']}"))
    if any(len(face) != 3 or any(index < 0 or index >= len(vertices) for index in face) for face in faces):
        raise ValueError(text(f"样本 {asset['file']} 的解析结果包含无效的网格索引",
                              f"Invalid mesh indices in {asset['file']}"))
    return dict(vertexCount=len(vertices), faceCount=len(faces))


def run_parser(worker, *arguments):
    result = subprocess.run([worker, *arguments], capture_output=True,
                            creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0)
    if result.returncode:
        raise ValueError(result.stderr.decode("utf-8", "replace").strip() or text("解析进程失败", "Parser process failed"))
    return result.stdout


def scan(request):
    root = Path(request["path"]).resolve(strict=True)
    if not root.is_dir():
        raise ValueError(text("请选择有效的资源目录", "Choose a valid asset folder"))
    candidates = [root / "data" / "assets", root / "assets", root]
    assets = next(p for p in candidates if p.is_dir())
    items = []
    audio_banks = []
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
                if request.get("nativeAudio"):
                    audio_banks.append(str(path))
                    continue
                import audio_export
                count = audio_export.subsong_count(str(path))
                for index in range(1, count + 1):
                    items.append(dict(name=f"{name[:-13]} #{index:03d}", file=name,
                                      path=str(path), category=3, subsong=index))
                if count == 0:
                    print(text(f"无法读取音频条目: {path}", f"Cannot read audio entries: {path}"), file=sys.stderr)
            elif category is not None:
                # A map is represented by its baked terrain, with its level beside it.
                display = path.parent.name if name.lower() == "bstbaked.meshes" else path.stem
                items.append(dict(name=display, file=name, path=str(path), category=category, subsong=0))
    mesh_dirs = sorted({str(Path(a["path"]).parent) for a in items if a["category"] == 1})
    image_dirs = sorted({str(Path(a["path"]).parent) for a in items if a["category"] == 2})
    diagnostic = None
    if not items and not audio_banks:
        diagnostic = (text(f"扫描了 {inspected_files} 个文件，未发现可提取的原始资源。"
                      f"目录中有 {json_files} 个 JSON 文件。提取需要 .meshes、.mesh、.ktx 或 .streams.bank 原文件。",
                           f"Files scanned: {inspected_files} (JSON: {json_files}). No source assets found. Expected .meshes, .mesh, .ktx or .streams.bank files."))
        print(text(f"扫描目录: {assets}\n{diagnostic}", f"Scan folder: {assets}\n{diagnostic}"))
    return dict(items=sorted(items, key=lambda a: (a["category"], a["path"], a["subsong"])),
                meshDirs=mesh_dirs, imageDirs=image_dirs, diagnostic=diagnostic, root=str(assets),
                audioBanks=sorted(audio_banks))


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
                raise ValueError(text("请先在设置中导入解析脚本", "Import a parser script in Settings first"))
            register(load_backend(filename, kind))
        elif name.startswith(f"external-{kind}:"):
            from external_backends import load_directory_backend
            register(load_directory_backend(request.get("parserDirectory"), name, kind))
        elif kind == "terrain" and name in ("bstbake_csharp", "geo0_csharp"):
            class NativeTerrainBackend(backends.MeshesBackend):
                def is_available(self):
                    return True

                def parse_to_obj_data(self, path):
                    operation = "--read-geo" if self.name == "geo0_csharp" else "--read-terrain"
                    # Keep the sign on coordinates reflected across the X/Z axes.
                    data = json.loads(run_parser(self.worker, operation, path),
                                      parse_int=lambda value: -0.0 if value == "-0" else int(value))
                    return data["vertices"], data["faces"], data["colors"], data["materials"]

            backend = NativeTerrainBackend()
            backend.name, backend.description, backend.worker = name, text("SkyVEx C# 地形解析器", "SkyVEx C# terrain parser"), request["parserWorker"]
            register(backend)
        elif kind == "model" and name == "mesh_parser_csharp":
            from native_mesh_backend import NativeMeshBackend
            register(request["_sessions"].enter_context(NativeMeshBackend(request["meshWorker"])))
        available = registry()
        if name not in available or not available[name].is_available():
            raise ValueError(text(f"解析模块不可用: {name}", f"Parser unavailable: {name}"))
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
                raise ValueError(text(f"压缩包中存在不安全的资源路径: {entry.filename!r}",
                                      f"Unsafe archive path: {entry.filename!r}"))
            key = path.as_posix().casefold()
            if key in seen:
                raise ValueError(text(f"压缩包中有重复资源路径: {entry.filename!r}",
                                      f"Duplicate archive path: {entry.filename!r}"))
            seen.add(key)
            entries.append((entry, path))
        if not entries:
            raise ValueError(text("压缩包内没有可识别的模型、地形、关卡定义、纹理或音频文件", "No supported assets found in this archive"))
        if sum(entry.file_size for entry, _ in entries) > shutil.disk_usage(destination).free:
            raise OSError(text("临时目录所在磁盘空间不足，无法解包资源", "Insufficient space to extract assets"))
        print(text(f"从 {source.name} 解包 {len(entries)} 个资源文件…",
                   f"Extracting {len(entries)} assets from {source.name}…"))
        for index, (entry, path) in enumerate(entries, 1):
            output = destination.joinpath(*path.parts)
            output.parent.mkdir(parents=True, exist_ok=True)
            with archive.open(entry) as original, output.open("xb") as extracted:
                shutil.copyfileobj(original, extracted, 1024 * 1024)
            if index % 256 == 0 or index == len(entries):
                print(text(f"已解包 {index}/{len(entries)} 个资源文件",
                           f"Extracted {index}/{len(entries)} assets"))
    catalog = scan({"path": str(destination), "nativeAudio": request.get("nativeAudio")})
    if not catalog["items"] and not catalog["audioBanks"]:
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
            print(text(f"[WARN] 标记扫描失败: {level} · {error}",
                       f"[WARN] Marker scan failed: {level} · {error}"))
    if not scanned and failed:
        raise ValueError(text("所有关卡定义均解析失败，详见输出日志", "All levels failed to parse. See the console."))
    return dict(classes=sorted(classes, key=str.casefold), scanned=scanned, failed=failed)


def scene_geometry(request):
    import bintojson
    exp = engine(request, {"modelBackend"})
    source = request["asset"]["path"]
    worker = request.get("parserWorker")
    level = json.loads(run_parser(worker, "--read-level", source)) if worker else bintojson.parse_bin(source)
    nodes = level["BSTNodes"]
    instances, markers = exp.collect_instances(nodes)
    vertices, faces = [], []
    loaded = {}

    def add_geometry(points, triangles):
        offset = len(vertices)
        vertices.extend(points)
        faces.extend(tuple(offset + index for index in triangle) for triangle in triangles)

    for instance in instances:
        resource = instance["resource"]
        if resource not in loaded:
            path = next((path for folder in request.get("meshDirs", [])
                         if (path := exp.find_mesh_file(folder, resource))), None)
            loaded[resource] = exp.parse_mesh_file(path) if path else ([], [], [])
        points, _, triangles = loaded[resource]
        if points and triangles:
            add_geometry(exp.transform_vertices(points, instance["matrix"]), triangles)

    blob_matrices = []
    for node in nodes.values():
        props = node.get("TerrainBlob")
        if props is None:
            continue
        transform = exp._transform_floats(props)
        if transform is not None and all(math.isfinite(float(value)) for value in transform[:16]):
            blob_matrices.append(transform)
    if blob_matrices:
        # Approximate volume using a unit sphere transformed by the scene node.
        # The game-generated terrain surface is only available from a baked mesh.
        segments, bands = 16, 8
        points = [(0., 1., 0.)]
        for band in range(1, bands):
            latitude = math.pi * band / bands
            for segment in range(segments):
                longitude = math.tau * segment / segments
                points.append((math.sin(latitude) * math.cos(longitude), math.cos(latitude),
                               math.sin(latitude) * math.sin(longitude)))
        points.append((0., -1., 0.))
        triangles = []
        for segment in range(segments):
            following = (segment + 1) % segments
            triangles.extend(((0, 1 + following, 1 + segment),
                              (len(points) - 1, len(points) - 1 - segments + segment,
                               len(points) - 1 - segments + following)))
            for band in range(bands - 2):
                first = 1 + band * segments
                a, b = first + segment, first + following
                triangles.extend(((a, b, a + segments), (b, b + segments, a + segments)))
        for matrix in blob_matrices:
            add_geometry(exp.transform_vertices(points, matrix), triangles)
        note = text(f"{len(blob_matrices)} 个地形体积（近似预览）",
                    f"{len(blob_matrices)} terrain volumes (approximation)")
    elif faces:
        note = text("场景模型预览", "Scene model preview")
    else:
        for marker in markers:
            add_geometry(*exp.octahedron_marker(marker["x"], marker["y"], marker["z"]))
        note = text("场景标记预览", "Scene marker preview")
    if not faces:
        raise ValueError(text("场景定义中没有可预览的模型、地形体积或标记", "No models, terrain volumes or markers to preview"))
    return vertices, faces, [], note


def geometry(request):
    item = request["asset"]
    exp = engine(request, {"terrainBackend"} if item["category"] == 0 else {"modelBackend"})
    if item["category"] == 0:
        vertices, faces, colors, _ = exp.parse_meshes_to_obj_data(item["path"])
    else:
        vertices, _, faces = exp.parse_mesh_file(item["path"])
        colors = []
    if not vertices or not faces:
        raise ValueError(text("解析结果为空，请检查文件格式和解析模块", "Empty result. Check the file format and parser."))
    return vertices, faces, colors


def preview(request):
    item = request["asset"]
    work = Path(request["work"])
    work.mkdir(parents=True, exist_ok=True)
    if item["category"] < 2:
        note = None
        if item["file"].lower() == "objects.level.bin":
            vertices, faces, colors, note = scene_geometry(request)
        else:
            vertices, faces, colors = geometry(request)
        result = dict(vertices=[vertex[:3] for vertex in vertices],
                      faces=[[int(index) for index in face] for face in faces],
                      colors=[color[:3] for color in colors] if len(colors) == len(vertices) else [],
                      vertexCount=len(vertices), faceCount=len(faces), previewNote=note)
        target = work / "geometry.json"
        target.write_text(json.dumps(result, allow_nan=False), encoding="utf-8")
        return dict(path=str(target), kind="geometry")
    if item["category"] == 2:
        exp = engine(request, set())
        target = work / "preview.png"
        if not exp._decode_ktx(item["path"], str(target)):
            raise ValueError(text("纹理解码失败，请检查 Pillow、texture2ddecoder 及 KTX 格式",
                                  "Texture decoding failed. Check Pillow, texture2ddecoder and the KTX format."))
        return dict(path=str(target), kind="image")
    import audio_export
    target = work / "preview.wav"
    if not audio_export.decode_subsong(item["path"], item["subsong"], str(target)):
        raise ValueError(text("音频解码失败，请检查 vgmstream 及资源文件",
                              "Audio decoding failed. Check vgmstream and the source file."))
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
        options = {}
        if worker := request.get("parserWorker"):
            options["read_level"] = lambda path: json.loads(run_parser(worker, "--read-level", path))
            def decode_texture(source, target):
                try:
                    run_parser(worker, "--decode-texture", source, target)
                    return True
                except (OSError, ValueError) as error:
                    print(text(f"[WARN] 贴图解码失败: {source} · {error}",
                               f"[WARN] Texture decoding failed: {source} · {error}"))
                    return False
            options["decode_texture"] = decode_texture
        mesh_dirs = request.get("meshDirs", [])
        ok = exp.export_single_map(str(Path(item["path"]).parent), mesh_dirs[0] if mesh_dirs else "",
                                   str(work), request.get("markers", False), request.get("markerClasses"), log,
                                   image_dirs=request.get("imageDirs", []) if request.get("textures") else None,
                                   mesh_folders=mesh_dirs[1:], **options)
        if not ok or not any(log.get(key, 0) for key in ("terrain_tris", "models_instances", "markers_count")):
            raise ValueError(log.get("error", text("地图未产生可导出的几何数据", "No map geometry to export")))
        print(text(f"地图导出: {log.get('terrain_verts', 0)} 顶点, "
              f"{log.get('terrain_tris', 0)} 面, {log.get('models_instances', 0)} 个模型实例, "
              f"{log.get('textures_count', 0)} 张纹理, {log.get('markers_count', 0)} 个标记",
                   f"Map export: {log.get('terrain_verts', 0)} vertices, {log.get('terrain_tris', 0)} faces, {log.get('models_instances', 0)} instances, {log.get('textures_count', 0)} textures, {log.get('markers_count', 0)} markers"))
        if log.get("models_missing", 0) or log.get("models_empty", 0):
            print(text(f"[WARN] 模型缺失 {log.get('models_missing', 0)} 个，"
                  f"无法解析 {log.get('models_empty', 0)} 个",
                       f"[WARN] Missing models: {log.get('models_missing', 0)}, unparsed: {log.get('models_empty', 0)}"))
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
            raise ValueError(text("没有可导出的模型几何数据", "No mesh geometry to export"))
        scene = exp.ObjScene(name)
        scene.add_material("model", (.75, .73, .68))
        scene.add_object(name, "model", vertices, faces, uvs)
        scene.write(str(work / f"{name}.obj"), str(work / f"{name}.mtl"))
        if not request.get("materials", True):
            strip_materials(work)
    elif item["category"] == 2:
        exp = engine(request, set())
        if not exp._decode_ktx(item["path"], str(work / f"{name}.png")):
            raise ValueError(text("纹理解码失败", "Texture decoding failed"))
    else:
        import audio_export
        if not audio_export.decode_subsong(item["path"], item["subsong"], str(work / f"{name}.wav")):
            raise ValueError(text("音频解码失败", "Audio decoding failed"))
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
    global _english
    request = json.load(sys.stdin)
    _english = request.get("language") == "en"
    with contextlib.redirect_stdout(sys.stderr), contextlib.ExitStack() as sessions:
        request["_sessions"] = sessions
        result = {"modules": lambda: modules(request), "probeParser": lambda: probe_parser(request),
                  "testParser": lambda: test_parser(request), "scan": lambda: scan(request),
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
