"""Local environment checks and reversible probe installation."""
from pathlib import Path
import subprocess,hashlib,shutil,datetime,os

def running():
    result=subprocess.run(["tasklist.exe","/FO","CSV","/NH"],capture_output=True,creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0))
    if result.returncode:raise RuntimeError("无法检查游戏进程，请确认系统 tasklist 可用。")
    return any(line.lower().startswith(b'"playhome') for line in result.stdout.splitlines())

def game_files(game):
    if not game.is_absolute():raise ValueError("请选择游戏根目录。")
    managed=game/"PlayHome64bit_Data/Managed"
    for n in ["UnityEngine.dll","Assembly-CSharp.dll","IllusionPlugin.dll"]:
        if not (managed/n).is_file():raise ValueError("游戏目录或 IPA 插件环境不完整，缺少 "+n)
    if not (game/"Plugins").is_dir():raise ValueError("未找到 Plugins，请先安装兼容的 IPA 插件加载器。")
    return managed

def check(game,blender,viewer):
    lines=[]
    try:game_files(game);lines.append("游戏与 IPA 环境：已找到")
    except Exception as e:lines.append("游戏与 IPA 环境："+str(e))
    for label,p in [("Blender",blender),("预览器",viewer)]:lines.append(label+"："+("已找到" if p.is_file() else "未设置有效 EXE"))
    try:lines.append("游戏进程："+("正在运行，安装前请退出" if running() else "未运行"))
    except Exception as e:lines.append(str(e))
    lines.append("GLB 转换需要 Blender 4.x；OBJ 导出无需 Blender。预览器可自行选择。")
    return "\n".join(lines)

def install(game,capture,source):
    game_files(game)
    if running():raise ValueError("请先退出 PlayHome 及其启动器，再安装探针。")
    if not capture.is_absolute():raise ValueError("快照目录必须是绝对路径。")
    if not source.is_file():raise FileNotFoundError("发行包缺少探针 DLL，请重新解压完整包。")
    capture.mkdir(parents=True,exist_ok=True)
    folder=game/"Plugins"; target=folder/"CharacterBridgeProbe.dll"; config=folder/"CharacterBridgeProbe.output.txt"
    backup=folder/"CharacterBridgeBackups"/datetime.datetime.now().strftime("%Y%m%d-%H%M%S-%f")
    backup.mkdir(parents=True)
    existed={p:p.exists() for p in [target,config]}
    for p,exists in existed.items():
        if exists:shutil.copy2(p,backup/p.name)
    try:
        shutil.copyfile(source,target)
        if hashlib.sha256(source.read_bytes()).digest()!=hashlib.sha256(target.read_bytes()).digest():raise IOError("探针校验失败")
        config.write_text(str(capture.resolve()),encoding="utf-8")
    except Exception:
        for p,exists in existed.items():
            if exists:shutil.copy2(backup/p.name,p)
            else:p.unlink(missing_ok=True)
        raise
    return "探针已安装并校验。原探针备份在\n"+str(backup)
