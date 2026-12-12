import pathlib
import sys

old = '#import <UnityFramework/UnityFramework.h>'
new = '#import "UnityLaunchABI.h"'
def patch_entry(text):
    if text.count(old) != 1:
        raise ValueError("Unexpected original Unity entry import")
    for required in ("bundle.principalClass getInstance", "runUIApplicationMainWithArgc:", "UnityFrameworkLoad()"):
        if required not in text:
            raise ValueError("Original Unity entry does not match verified launch ABI: "+required)
    return text.replace(old,new,1)

if __name__ == "__main__":
    if sys.argv[1:] == ["--self-test"]:
        example=old+'\nUnityFramework* UnityFrameworkLoad() { return [bundle.principalClass getInstance]; }\n[ufw runUIApplicationMainWithArgc:argc argv:argv];\n'
        assert patch_entry(example)==example.replace(old,new)
        try:
            patch_entry(old)
        except ValueError:
            pass
        else:
            raise AssertionError("Unexpected startup ABI accepted")
        print("Unity launch ABI shim regression tests passed")
    else:
        p=pathlib.Path(sys.argv[1])
        original=p.read_text(encoding="utf-8-sig")
        p.write_text(patch_entry(original),encoding="utf-8")
        print("Original launch code retained; only compile-time import changed")
