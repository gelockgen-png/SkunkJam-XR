"""Recover the original V017 assets byte-for-byte before a clean Unity build."""
from pathlib import Path
import hashlib, io, zipfile
root = Path(__file__).resolve().parents[1]
chunks = root / "BuildSupport" / "V018OriginalAssets"
parts = sorted(chunks.glob("part-*.bin"))
assert len(parts) == 18, f"Expected 18 chunks, found {len(parts)}"
data = b"".join(p.read_bytes() for p in parts)
assert len(data) == 3220528, "Archive length mismatch"
assert hashlib.sha256(data).hexdigest() == "ae38e9756eeaeb80dc216639e0076b5c528cab1726df7e2f800944c99e5de0f6", "Archive SHA-256 mismatch"
with zipfile.ZipFile(io.BytesIO(data)) as z:
    assert z.testzip() is None
    for item in z.infolist():
        path = Path(item.filename)
        assert not path.is_absolute() and ".." not in path.parts
        assert item.filename.startswith(("Assets/SkunkJamXRKit/", "Assets/Resources/SJGame/"))
        target = root / path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(z.read(item))
    print(f"Restored and verified {len(z.infolist())} original asset files.")
