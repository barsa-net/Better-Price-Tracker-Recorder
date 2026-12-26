"""Compare an existing official 2.6.0 MSI's executable with a local build.

Run on Windows after tools/build_recorder.py --build. This does not install
or launch the installer. The expected digests are for the original release.
"""
from pathlib import Path
from tempfile import TemporaryDirectory
import ctypes as c
import hashlib
import struct
import subprocess
import sys
import uuid

ROOT = Path(__file__).resolve().parents[1]
MSI = "6a88a42bce7c50bb63f60480cf13a8c30bf2e5b0d372b4b9ecadd507232214d3"
EXE = "02b7d3ca5613b00f5d3797ff712b2d65573533bed558eb898d7340be61aa5b1f"


def payload(path):
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != MSI:
        raise SystemExit("STOP: installer does not match the original 2.6.0 SHA-256.")
    with TemporaryDirectory() as tmp:
        folder = Path(tmp)
        copy = folder / "original.msi"
        copy.write_bytes(data)
        api = c.WinDLL("msi")
        db, view, record = (c.c_uint() for _ in range(3))
        def check(status):
            if status:
                raise OSError(f"MSI read failed with status {status}")
        try:
            check(api.MsiOpenDatabaseW(str(copy), None, c.byref(db)))
            query = "SELECT " + chr(96) + "Data" + chr(96) + " FROM _Streams WHERE " + chr(96) + "Name" + chr(96) + "='Data.cab'"
            check(api.MsiDatabaseOpenViewW(db, query, c.byref(view)))
            check(api.MsiViewExecute(view, 0))
            check(api.MsiViewFetch(view, c.byref(record)))
            size = c.c_uint(api.MsiRecordDataSize(record, 1))
            buf = c.create_string_buffer(size.value)
            check(api.MsiRecordReadStream(record, 1, buf, c.byref(size)))
            cabinet = folder / "payload.cab"
            cabinet.write_bytes(buf.raw[:size.value])
        finally:
            for handle in (record, view, db):
                if handle.value:
                    api.MsiCloseHandle(handle)
        subprocess.run(["expand.exe", str(cabinet), "-F:*", str(folder)],
                       check=True, stdout=subprocess.PIPE)
        exe = (folder / "RecorderExe").read_bytes()
        if hashlib.sha256(exe).hexdigest() != EXE:
            raise SystemExit("Unexpected application payload.")
        return exe


def normalized(data):
    # Specific to the Framework compiler and the metadata layout of 2.6.0.
    pe = struct.unpack_from("<I", data, 60)[0]
    if data[pe:pe+4] != b"PE\x00\x00":
        raise ValueError("Unexpected PE header")
    timestamp = pe + 8
    root = data.index(b"BSJB")
    offset, size = struct.unpack_from("<II", data, data.index(b"#GUID\0", root) - 8)
    if size != 16:
        raise ValueError("Expected one module ID")
    guid = root + offset
    ident = str(uuid.UUID(bytes_le=data[guid:guid+16])).upper().encode("ascii")
    prefix = b"<PrivateImplementationDetails>{"
    label = data.index(prefix + ident + b"}", root) + len(prefix)
    if not timestamp + 4 < root < label < label + 36 < guid:
        raise ValueError("Unexpected metadata layout")
    result = bytearray(data)
    for start, length in ((timestamp, 4), (label, 36), (guid, 16)):
        result[start:start+length] = bytes(length)
    return result


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Supply the path to the original 2.6.0 MSI.")
    expected = payload(Path(sys.argv[1]))
    actual = (ROOT / "dist/BPTRecorder.exe").read_bytes()
    if normalized(actual) != normalized(expected):
        raise SystemExit("Mismatch outside compiler metadata. Check source and compiler versions.")
    print("PASS original MSI and EXE hashes. Rebuilt EXE matches apart from timestamp and module ID.")
