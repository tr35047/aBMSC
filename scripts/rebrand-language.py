"""Update visible product names without changing legacy XML schemas or file extensions."""
from pathlib import Path
import re

root = Path(__file__).resolve().parents[1]
for file in (root / "misc" / "Data").glob("*.Lang.xml"):
    raw = file.read_bytes()
    if raw.startswith((b"\xff\xfe", b"\xfe\xff")):
        encoding = "utf-16"
    else:
        declaration = re.search(br'encoding=["\x27]([^"\x27]+)', raw[:100])
        encoding = declaration.group(1).decode("ascii") if declaration else "utf-8-sig"
        if encoding.lower() == "utf-8" and raw.startswith(b"\xef\xbb\xbf"):
            encoding = "utf-8-sig"
    text = raw.decode(encoding)

    def visible(match):
        value = match.group(1)
        value = value.replace("iBMSC二进制文件", "工程文件")
        value = value.replace("iBMSC 文件", "工程文件")
        value = value.replace("iBMSC Binary Format", "Project File")
        value = value.replace("iBMSC 2.x 皮肤文件", "旧版皮肤文件")
        value = value.replace("导入 iBMSC 2.x 版本皮肤文件", "旧版皮肤")
        value = value.replace("Load Theme File from iBMSC 2.x", "Legacy Theme")
        value = re.sub(r"(?<!\.)iBMSC", "aBMSC", value)
        return ">" + value + "<"

    text = re.sub(r">([^<>]*)<", visible, text)
    file.write_bytes(text.encode(encoding))
    print(file.name)
