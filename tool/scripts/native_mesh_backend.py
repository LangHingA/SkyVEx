"""Reuse one C# parser process across all .mesh files in a map export."""
import json
import struct
import subprocess

from backends import MeshBackend


class NativeMeshBackend(MeshBackend):
    name = "mesh_parser_csharp"
    description = "SkyVEx C# 模型解析器"

    def __init__(self, executable):
        self.executable = executable
        self.process = None

    def is_available(self):
        return True

    def __enter__(self):
        return self

    def __exit__(self, *exception):
        if self.process is not None:
            self.process.__exit__(*exception)

    def parse_mesh_file(self, mesh_path):
        if self.process is None:
            self.process = subprocess.Popen(
                [self.executable, "--mesh-worker"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        self.process.stdin.write((json.dumps(mesh_path) + "\n").encode("utf-8"))
        self.process.stdin.flush()
        vertices, = struct.unpack("<i", self._read(4))
        if vertices < 0:
            length, = struct.unpack("<i", self._read(4))
            raise ValueError(self._read(length).decode("utf-8"))
        uvs, faces = struct.unpack("<ii", self._read(8))
        return (self._read_array("<ddd", vertices), self._read_array("<dd", uvs),
                self._read_array("<iii", faces))

    def _read_array(self, fmt, count):
        layout = struct.Struct(fmt)
        return list(layout.iter_unpack(self._read(count * layout.size)))

    def _read(self, size):
        data = self.process.stdout.read(size)
        if len(data) != size:
            raise OSError("C# 解析进程提前退出")
        return data
