import pathlib
import sys
import tempfile
import zipfile

def extract(archive, out):
    out = pathlib.Path(out)
    with zipfile.ZipFile(archive) as z:
        files = [(entry, entry.filename.replace("\\", "/")) for entry in z.infolist()]
        projects = [(e, name) for e, name in files if name.endswith("Unity-iPhone.xcodeproj/project.pbxproj")]
        if len(projects) != 1:
            raise ValueError(f"Expected one Xcode project, found {[n for _,n in projects]}")
        prefix = projects[0][1][:-len("Unity-iPhone.xcodeproj/project.pbxproj")]
        entries = [(e,n) for e,n in files if n == prefix+"MainApp/main.mm"]
        if len(entries) != 1:
            raise ValueError(f"Entry source missing; candidates: {[n for _,n in files if n.endswith('/main.mm')]}")
        count = 0
        for e,name in files:
            if not name.startswith(prefix) or name.endswith("/"):
                continue
            rel=pathlib.PurePosixPath(name[len(prefix):])
            if not rel.parts or rel.is_absolute() or ".." in rel.parts or any(":" in p for p in rel.parts):
                raise ValueError(f"Unsafe ZIP path {name}")
            if str(rel) == "MainApp/main.mm" or rel.suffix in (".h",".hpp",".inl",".pch"):
                dest=out.joinpath(*rel.parts)
                dest.parent.mkdir(parents=True,exist_ok=True)
                dest.write_bytes(z.read(e))
                count += 1
        assert (out/"MainApp/main.mm").is_file()
        print(f"Extracted entry source and {count-1} headers from {prefix!r}")

def self_test():
    with tempfile.TemporaryDirectory() as temp:
        root=pathlib.Path(temp)
        for i,sep in enumerate(("\\", "/")):
            archive=root/f"test{i}.zip"
            with zipfile.ZipFile(archive,"w") as z:
                for path,data in {"iOS/Unity-iPhone.xcodeproj/project.pbxproj":"project","iOS/MainApp/main.mm":"main","iOS/Classes/Prefix.pch":"header","iOS/Classes/main.mm":"wrong entry"}.items():
                    z.writestr(path.replace("/",sep),data)
            out=root/f"out{i}"
            extract(archive,out)
            assert (out/"MainApp/main.mm").read_text()=="main"
            assert (out/"Classes/Prefix.pch").read_text()=="header"
            assert not (out/"Classes/main.mm").exists()
        print("Windows and Unix ZIP path regression tests passed")

if __name__=="__main__":
    if sys.argv[1:] == ["--self-test"]:
        self_test()
    else:
        extract(sys.argv[1],sys.argv[2])
