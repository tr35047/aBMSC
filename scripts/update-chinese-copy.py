"""Normalize existing Chinese labels while preserving the language file encoding."""
from pathlib import Path
import re

root = Path(__file__).resolve().parents[1]
file = root / "misc" / "Data" / "chs.Lang.xml"
raw = file.read_bytes()
encoding = "utf-16" if raw.startswith((b"\xff\xfe", b"\xfe\xff")) else "utf-8-sig"
text = raw.decode(encoding)
replacements = {
    "从开始处播放": "从头播放",
    "从当前小节播放": "当前位置",
    "停止播放": "停止",
    "播放器设置": "播放设置",
    "播放器参数设置": "播放设置",
    "查找 / 删除 / 替换": "查找替换",
    "面条输入方式 - NT/BMSE": "输入模式",
    "面条输入模式 - NoteTool/BMSE": "输入模式",
    "单击播放Key音": "单击试听",
    "Note上显示文件名": "显示音名",
    "时间选择工具": "时间选区",
    "Note转换": "音符转换",
    "选区开始位置": "选区起点",
    "选区分割位置": "分割位置",
    "关机之前你得告诉我你要保存不 -_,-": "关机前保存更改？",
    "就算你用任务管理器你还是得告诉我你要保存不 -_,-": "退出前保存更改？",
    "请输入一个标签。": "音符标签",
    "请输入一个值。": "音符数值",
    "请输入变速值。": "BPM",
    "请输入STOP值。": "STOP",
    "当按下“/”键时，更改格线为：": "快捷格线",
    "设置将在下次启动程序时生效。": "重启后生效",
    "删除模式已取消，请鼠标右键单击删除Note.": "右键删除音符",
    "检测到Note重叠。请增加BMS最大格线设置。": "音符重叠，需增大格线",
    "是否将 iBMSC 设置为打开所有 {} 文件的默认程序？": "设为 {} 默认程序？",
    "找到 {} 个自动保存文件。是否恢复这些文件？": "恢复 {} 个自动保存文件？",
    "鼠标进入编辑区域时自动设置焦点": "移入时聚焦",
    "编辑区域无焦点时首次单击无操作": "首次单击聚焦",
    "鼠标单击编辑区域时停止播放预览": "单击停止试听",
    "扩展多字节 BPM 数量至 1296 个": "BPM 扩展至 1296",
    "扩展 STOP 数量至 1296 个": "STOP 扩展至 1296",
    "注：背景音和STOP值不会被导入。": "不含背景音与 STOP",
    "设置文件关联": "文件关联",
    "鼠标经过Note时边框颜色": "悬停边框",
    "选中Note时边框颜色": "选中边框",
    "调整Note长度时边框颜色": "长音边框",
    "鼠标中键释放灵敏度": "中键灵敏度",
    "（时间选择模式）光标灵敏度": "选区灵敏度",
    "（时间选择模式）鼠标经过时边框": "选区悬停边框",
}
for old, new in replacements.items():
    text = text.replace(old, new)
file.write_bytes(text.encode(encoding))

# Windows PowerShell 5.1 recognizes non-ASCII script literals with a UTF-8 BOM.
for script in (root / "scripts").glob("*.ps1"):
    script.write_text(script.read_text(encoding="utf-8-sig"), encoding="utf-8-sig")
print(file)
