"""Repackage an already compiled, unsigned iOS app; preserve all unrelated entries."""
import base64
import copy
import hashlib
import pathlib
import plistlib
import stat
import struct
import sys
import tempfile
import zipfile
import zlib

ROOK_SHA = "67de7b761323648bec63505a1eb0b14f273a0d86a7039dbbf1a3416a1d1057bf"
def sha(data):
    return hashlib.sha256(data).hexdigest()

def check_executable(data):
    assert len(data) >= 32, "Truncated executable"
    magic, cpu, subtype, filetype, ncmds, sizeofcmds, flags, reserved = struct.unpack_from("<8I", data)
    assert magic == 0xfeedfacf and cpu == 0x0100000c and filetype == 2, "Expected thin ARM64 Mach-O executable"
    assert 32 + sizeofcmds <= len(data), "Truncated Mach-O load commands"
    off = 32
    ios = False
    for _ in range(ncmds):
        assert off + 8 <= 32 + sizeofcmds, "Invalid Mach-O load command"
        cmd, size = struct.unpack_from("<II", data, off)
        assert size >= 8 and off + size <= 32 + sizeofcmds, "Invalid Mach-O command size"
        if cmd == 0x32:
            assert size >= 24
            ios |= struct.unpack_from("<I", data, off+8)[0] == 2
        if cmd == 0x25:
            ios = True
        off += size
    assert off == 32 + sizeofcmds and ios, "Expected iOS device binary (not simulator)"

def pack(base, app, exe, out, expected_rook_sha=ROOK_SHA):
    base, app, out = map(pathlib.Path,(base,app,out))
    assert pathlib.PurePosixPath(exe).name == exe
    prefix = "Payload/"+app.name+"/"
    names = [exe,"Info.plist","RookLOD.b64","AprilTag-LICENSE.txt"]
    payload = {n:(app/n).read_bytes() for n in names}
    check_executable(payload[exe])
    meta=plistlib.loads(payload["Info.plist"])
    assert meta["CFBundleExecutable"] == exe and meta["CFBundleShortVersionString"] == "0.1.0" and str(meta["CFBundleVersion"]) == "10"
    assert sha(zlib.decompress(base64.b64decode(payload["RookLOD.b64"]))) == expected_rook_sha
    assert payload["AprilTag-LICENSE.txt"].strip()
    expected = {}
    with zipfile.ZipFile(base) as a, zipfile.ZipFile(out,"w",allowZip64=True) as b:
        original=plistlib.loads(a.read(prefix+"Info.plist"))
        assert original["CFBundleIdentifier"]==meta["CFBundleIdentifier"]
        assert original["CFBundleExecutable"]==exe
        for key in ("NSBluetoothAlwaysUsageDescription","NSCameraUsageDescription"):
            assert meta.get(key) and meta[key]==original.get(key), f"Lost permission {key}"
        assert prefix+exe in a.namelist(), "Original executable missing"
        changed=set()
        for entry in a.infolist():
            name=entry.filename
            if name.startswith(prefix+"_CodeSignature/"):
                continue
            assert name not in expected, f"Duplicate ZIP entry {name}"
            rel=name[len(prefix):] if name.startswith(prefix) else ""
            info=copy.copy(entry)
            if rel in payload:
                data=payload[rel]
                changed.add(rel)
                if rel==exe:
                    info.create_system=3
                    info.external_attr=(stat.S_IFREG|0o755)<<16
            else:
                data=a.read(entry)
            if name.endswith(".plist"):
                info.compress_type=zipfile.ZIP_STORED
            b.writestr(info,data)
            expected[name]=(sha(data),len(data))
        for name in names:
            if name in changed:
                continue
            info=zipfile.ZipInfo(prefix+name)
            info.create_system=3
            info.external_attr=(stat.S_IFREG|0o644)<<16
            info.compress_type=zipfile.ZIP_DEFLATED
            b.writestr(info,payload[name])
            expected[prefix+name]=(sha(payload[name]),len(payload[name]))
    with zipfile.ZipFile(base) as a,zipfile.ZipFile(out) as b:
        assert b.testzip() is None
        assert len(b.infolist())==len(expected) and set(b.namelist())==set(expected)
        for name,(digest,length) in expected.items():
            data=b.read(name)
            assert len(data)==length and sha(data)==digest, f"ZIP verification failed: {name}"
        unaffected=[e.filename for e in a.infolist() if e.filename not in {prefix+n for n in names} and not e.filename.startswith(prefix+"_CodeSignature/")]
        for name in unaffected:
            assert sha(a.read(name))==expected[name][0], f"Changed original file {name}"
        assert any(n.startswith(prefix+"Frameworks/UnityFramework.framework/") for n in unaffected)
        assert b.getinfo(prefix+exe).external_attr >> 16 & 0o111 == 0o111
        assert b.getinfo(prefix+"Info.plist").compress_type == zipfile.ZIP_STORED
    print(f"IPA verified: {len(expected)} files, {len(unaffected)} original entries byte-identical, {out.stat().st_size} bytes")

def self_test():
    with tempfile.TemporaryDirectory() as tmp:
        root=pathlib.Path(tmp)
        app=root/"SkunkJamXR.app";app.mkdir()
        exe="SkunkJamXR";prefix="Payload/"+app.name+"/"
        # Minimal structurally valid test header, never shipped as an app.
        mach=struct.pack("<8I",0xfeedfacf,0x0100000c,0,2,1,24,0,0)+struct.pack("<6I",0x32,24,2,0x100000,0x120000,0)
        check_executable(mach)
        for bad in (b"no",mach[:4]+struct.pack("<I",7)+mach[8:],mach[:40]+struct.pack("<I",7)+mach[44:]):
            try: check_executable(bad)
            except AssertionError: pass
            else: raise AssertionError("Accepted malformed or non-device binary")
        old={"CFBundleIdentifier":"test.skunkjam","CFBundleExecutable":exe,"CFBundleShortVersionString":"0.0.9","CFBundleVersion":"9","NSBluetoothAlwaysUsageDescription":"Bluetooth","NSCameraUsageDescription":"Camera"}
        new=dict(old,CFBundleShortVersionString="0.1.0",CFBundleVersion="10")
        base=root/"base.ipa";out=root/"new.ipa"
        with zipfile.ZipFile(base,"w") as z:
            z.writestr(prefix+exe,b"old executable")
            z.writestr(prefix+"Info.plist",plistlib.dumps(old))
            z.writestr(prefix+"Frameworks/UnityFramework.framework/UnityFramework",b"compiled engine")
            z.writestr(prefix+"Data/level0",b"unchanged Unity data")
            z.writestr(prefix+"_CodeSignature/CodeResources",b"old signature")
        (app/exe).write_bytes(mach)
        (app/"Info.plist").write_bytes(plistlib.dumps(new))
        rook=b"test-only";(app/"RookLOD.b64").write_bytes(base64.b64encode(zlib.compress(rook)))
        (app/"AprilTag-LICENSE.txt").write_text("test license")
        pack(base,app,exe,out,sha(rook))
        with zipfile.ZipFile(out) as z:
            assert prefix+"_CodeSignature/CodeResources" not in z.namelist()
            assert z.read(prefix+exe)==mach
        print("IPA repack regression test passed")

if __name__=="__main__":
    if sys.argv[1:]==["--self-test"]: self_test()
    else: pack(*sys.argv[1:])
