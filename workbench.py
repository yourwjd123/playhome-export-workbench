"""Watch completed F9 snapshots, publish chosen files, and preview the results."""
import json
import os
from pathlib import Path
import queue
import shutil
import struct
import subprocess
import threading
import tkinter as tk
from tkinter import filedialog, messagebox, ttk
from uuid import uuid4
from tempfile import TemporaryDirectory
from materials02 import prepare

import sys
ROOT=Path(sys.executable).resolve().parent if getattr(sys,"frozen",False) else Path(__file__).resolve().parent
RES=Path(getattr(sys,"_MEIPASS",ROOT))
SOURCE=ROOT/"captures"
PROBE_LOG=Path(os.environ.get("TEMP",str(ROOT)))/"PlayHome-CharacterBridge-Probe.log"
CONFIG=ROOT/"settings.json"
DEFAULT_VIEWER=Path("")
DEFAULT_BLENDER=Path("")


def completed():
    return sorted(p for p in SOURCE.glob("PlayHome-*")
                  if (p/"capture.txt").is_file() and (p/"manifest.json").is_file())


def last_probe_error():
    try:
        with PROBE_LOG.open("rb") as log:
            log.seek(max(0,log.seek(0,os.SEEK_END)-16384))
            return next((line for line in reversed(log.read().decode("utf8",errors="replace").splitlines())
                         if " capture error=" in line),"")
    except OSError:
        return ""


def publish(source,destination,kind,white,blender):
    info=json.loads((source/"manifest.json").read_text(encoding="utf-8-sig"))
    models=[source/f for f in info["models"]]
    if not models or any(p.parent!=source or not p.is_file() for p in models):
        raise ValueError("快照中没有完整的人物 OBJ")
    if (source/"rig-1").is_dir() and kind=="GLB" and len(models)!=1:
        raise ValueError("带骨骼 GLB 暂仅支持单个人物，请在单人编辑界面重新按 F7。")
    destination.mkdir(parents=True,exist_ok=True)
    label=source.name.removeprefix("PlayHome-OBJ-").removeprefix("PlayHome-Rig-")
    day,clock,_=label.split("-")
    label=f"{day}-{clock[:2]}-{clock[2:4]}"
    name=f"PlayHome-{label}-{'Rig-' if (source/'rig-1').is_dir() and kind=='GLB' else ''}{'White' if white else 'Textured'}"
    suffix=1
    def output(n):
        return destination/(n+(".glb" if kind=="GLB" else "-OBJ"))
    final=output(name)
    while final.exists():
        suffix+=1
        final=output(f"{name}-{suffix}")
    if kind=="GLB":
        if not blender.is_file():
            raise ValueError("生成 GLB 前请指定 Blender 的 blender.exe")
        temp=destination/f".export-{uuid4().hex}.glb"
        try:
            with TemporaryDirectory(prefix="playhome-export-02-") as staging:
                inputs=source
                if not white:
                    inputs=Path(staging)/"snapshot"
                    shutil.copytree(source,inputs)
                    prepare(inputs)
                result=subprocess.run([str(blender),"-b","--factory-startup","--python-exit-code","1",
                                       "--python",str(RES/"convert_glb.py"),"--",str(inputs),str(temp),str(int(white))],
                                      capture_output=True,text=True,errors="replace",timeout=360,
                                      creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0))
            if result.returncode or not temp.is_file():
                raise ValueError("GLB 转换失败\n"+"\n".join((result.stdout+result.stderr).splitlines()[-10:]))
            with temp.open("rb") as f:
                magic,version,length=struct.unpack("<4sII",f.read(12))
                if (magic,version,length)!=(b"glTF",2,temp.stat().st_size):
                    raise ValueError("GLB 文件校验失败")
            temp.rename(final)
        finally:
            temp.unlink(missing_ok=True)
        return [final]
    stage=destination/f".export-{uuid4().hex}"
    resolved_names=[f"{final.name.removesuffix('-OBJ')}-{model.stem}.obj" for model in models]
    try:
        if white:
            stage.mkdir()
            for model,filename in zip(models,resolved_names):
                with model.open(encoding="utf-8-sig") as src,(stage/filename).open("w",encoding="utf8") as out:
                    out.writelines(line for line in src if line.split(maxsplit=1)[:1] not in (["mtllib"],["usemtl"]))
            for aux in (*source.glob("*.appearance.json"),source/"capture.txt"):
                if aux.is_file():
                    shutil.copy2(aux,stage/aux.name)
        else:
            shutil.copytree(source,stage)
            prepare(stage)
            for model,filename in zip(models,resolved_names):
                (stage/model.name).rename(stage/filename)
            manifest=stage/"manifest.json"
            data=json.loads(manifest.read_text(encoding="utf8"))
            data["models"]=resolved_names
            manifest.write_text(json.dumps(data,ensure_ascii=False),encoding="utf8")
        for model,filename in zip(models,resolved_names):
            details=stage/(model.stem+".appearance.json")
            if details.is_file():
                details.rename(stage/(Path(filename).stem+".appearance.json"))
        stage.rename(final)
    finally:
        if stage.exists():
            shutil.rmtree(stage)
    return [final/name for name in resolved_names]


def recycle(path):
    recycle_bin=path.parent/"回收区"
    if recycle_bin.is_symlink():
        raise OSError("回收区路径无效")
    recycle_bin.mkdir(exist_ok=True)
    target=recycle_bin/path.name
    if target.exists():
        target=recycle_bin/f"{path.stem}-{uuid4().hex[:8]}{path.suffix}"
    path.rename(target)
    return target


class Workbench:
    def __init__(self,window):
        self.window=window
        self.window.title("PlayHome 导出工作台 0.4")
        self.window.geometry("980x700")
        try:
            saved=json.loads(CONFIG.read_text(encoding="utf8"))
        except (OSError,ValueError):
            saved={}
        self.game=tk.StringVar(value=saved.get("game",""))
        self.capture=tk.StringVar(value=saved.get("capture",str(ROOT/"captures")))
        global SOURCE
        SOURCE=Path(self.capture.get())
        self.owned={Path(k):Path(v) for k,v in saved.get("owned",{}).items() if Path(k).is_file()}
        self.destination=tk.StringVar(value=saved.get("directory",str(ROOT/"输出")))
        self.viewer=tk.StringVar(value=saved.get("viewer",str(DEFAULT_VIEWER)))
        self.blender=tk.StringVar(value=saved.get("blender",str(DEFAULT_BLENDER)))
        self.kind=tk.StringVar(value=saved.get("kind","GLB"))
        self.appearance=tk.StringVar(value=saved.get("appearance","带贴图"))
        self.autopreview=tk.BooleanVar(value=saved.get("autopreview",False))
        self.status=tk.StringVar(value="F9 导出静态快照，F7 导出骨骼快照。首次使用请退出游戏并安装探针。")
        self.seen=set(completed())
        self.probe_error=last_probe_error()
        self.pending=queue.Queue()
        self.results=queue.Queue()
        self.files=[]
        self.active=0
        threading.Thread(target=self.worker,daemon=True).start()
        self.interface()
        for path in reversed(self.owned):
            self.add(path)
        window.after(750,self.poll)
        window.protocol("WM_DELETE_WINDOW",self.close)

    def interface(self):
        pane=ttk.Frame(self.window,padding=18)
        pane.pack(fill="both",expand=True)
        ttk.Label(pane,text="导出工作台 0.4",font=("Microsoft YaHei UI",18,"bold")).pack(anchor="w")
        ttk.Label(pane,text="F9 静态导出 · F7 带骨骼 GLB · 请先设置游戏目录并安装探针，重新启动游戏。").pack(anchor="w",pady=(4,12))
        for label,var,directory in (("游戏根目录",self.game,True),("快照目录",self.capture,True),("输出目录",self.destination,True),("Castle 预览器",self.viewer,False),("Blender",self.blender,False)):
            row=ttk.Frame(pane);row.pack(fill="x",pady=3)
            ttk.Label(row,text=label,width=15).pack(side="left")
            ttk.Entry(row,textvariable=var).pack(side="left",fill="x",expand=True)
            ttk.Button(row,text="选择…",command=lambda v=var,d=directory:self.choose(v,d)).pack(side="left",padx=(7,0))
        setup=ttk.Frame(pane);setup.pack(fill="x",pady=6)
        for text,callback in (("检查环境",self.check_environment),("安装 / 更新探针",self.install_probe),("打开快照目录",self.open_captures)):
            ttk.Button(setup,text=text,command=callback).pack(side="left",padx=(0,8))
        controls=ttk.Frame(pane);controls.pack(fill="x",pady=10)
        for title,var,values in (("格式",self.kind,["OBJ","GLB"]),("外观",self.appearance,["带贴图","白模"])):
            ttk.Label(controls,text=title).pack(side="left",padx=(0,4))
            ttk.Combobox(controls,textvariable=var,values=values,state="readonly",width=9).pack(side="left",padx=(0,12))
        ttk.Checkbutton(controls,text="生成后自动预览",variable=self.autopreview).pack(side="left")
        self.list=tk.Listbox(pane,selectmode="browse",height=10)
        self.list.pack(fill="both",expand=True)
        self.list.bind("<Double-Button-1>",lambda _:self.preview())
        actions=ttk.Frame(pane);actions.pack(fill="x",pady=8)
        for text,callback in (("处理最近一次采集",self.latest),("预览选中模型",self.preview),
                              ("打开已有模型…",self.open_model),("打开所在目录",self.open_folder),
                              ("删除导出…",self.delete_export)):
            ttk.Button(actions,text=text,command=callback).pack(side="left",padx=(0,6))
        ttk.Label(pane,textvariable=self.status,wraplength=730).pack(fill="x",pady=4)

    def check_environment(self):
        from setup_tools import check
        messagebox.showinfo("环境检查",check(Path(self.game.get()),Path(self.blender.get()),Path(self.viewer.get())),parent=self.window)

    def open_captures(self):
        Path(self.capture.get()).mkdir(parents=True,exist_ok=True)
        os.startfile(self.capture.get())

    def install_probe(self):
        if self.active:
            messagebox.showwarning("请稍候","请等待导出完成。",parent=self.window);return
        from setup_tools import install
        try:
            self.save()
            result=install(Path(self.game.get()),Path(self.capture.get()),RES/"probe/CharacterBridgeProbe.dll")
            messagebox.showinfo("探针安装",result+"\n请重新启动游戏后按 F9 或 F7。",parent=self.window)
        except Exception as e:
            messagebox.showerror("安装未完成",str(e),parent=self.window)

    def choose(self,var,directory):
        path=Path(var.get())
        if directory:
            selected=filedialog.askdirectory(parent=self.window,mustexist=False,
                                             initialdir=str(path if path.is_dir() else ROOT))
        else:
            selected=filedialog.askopenfilename(parent=self.window,filetypes=[("程序","*.exe")])
        if selected:
            var.set(selected)
            if var is self.capture:
                global SOURCE
                SOURCE=Path(selected); self.seen=set(completed())
            self.save()

    def save(self):
        global SOURCE
        capture=Path(self.capture.get())
        if not capture.is_absolute():raise ValueError("请选择绝对快照目录")
        if capture!=SOURCE:
            SOURCE=capture; self.seen=set(completed())
        CONFIG.write_text(json.dumps(dict(game=self.game.get(),capture=self.capture.get(),directory=self.destination.get(),viewer=self.viewer.get(),
                                          blender=self.blender.get(),kind=self.kind.get(),
                                          appearance=self.appearance.get(),autopreview=self.autopreview.get(),
                                          owned={str(path):str(root) for path,root in self.owned.items()}),
                                     ensure_ascii=False,indent=2),encoding="utf8")

    def close(self):
        if self.active:
            self.status.set("正在生成，请等处理完成后再关闭。")
            return
        self.save()
        self.window.destroy()

    def enqueue(self,source):
        text=self.destination.get().strip()
        if not text or not Path(text).is_absolute():
            self.status.set("请先选择有效的绝对输出目录。")
            return
        self.active+=1
        self.save()
        self.status.set(f"正在处理 {source.name}，队列 {self.active} 项。")
        self.pending.put((source,Path(text),self.kind.get(),self.appearance.get()=="白模",Path(self.blender.get())))

    def latest(self):
        source=max((p for p in SOURCE.glob("PlayHome-*") if p.is_dir()),key=lambda p:p.stat().st_mtime,default=None)
        if source is None:
            self.status.set("还没有 F9 导出记录。")
        elif not ((source/"capture.txt").is_file() and (source/"manifest.json").is_file()):
            error=last_probe_error().partition(" capture error=")[2]
            self.status.set("最近一次采集 尚未完成，没有使用较早的快照。"+("\n"+error if error else ""))
        else:
            self.seen.add(source)
            self.enqueue(source)

    def worker(self):
        while True:
            try:
                self.results.put((publish(*self.pending.get()),None))
            except Exception as problem:
                self.results.put((None,str(problem)))

    def poll(self):
        error=last_probe_error()
        if error and error!=self.probe_error:
            self.status.set("游戏内采集失败。\n"+error.partition(" capture error=")[2])
        self.probe_error=error
        for source in completed():
            if source not in self.seen:
                self.seen.add(source)
                self.enqueue(source)
        while not self.results.empty():
            files,error=self.results.get_nowait()
            self.active-=1
            if error:
                self.status.set(error)
            else:
                for path in files:
                    self.owned[path]=path if path.suffix.lower()==".glb" else path.parent
                    self.add(path)
                self.save()
                self.status.set("已生成 "+str(files[-1]))
                if self.autopreview.get():
                    self.preview()
        self.window.after(750,self.poll)

    def selected(self):
        picked=self.list.curselection()
        return self.files[picked[0]] if picked else None

    def add(self,path):
        self.files.insert(0,path)
        self.list.insert(0,str(path))
        self.list.selection_clear(0,"end")
        self.list.selection_set(0)

    def preview(self):
        path=self.selected()
        viewer=Path(self.viewer.get())
        if not path or not path.is_file():
            self.status.set("请选择一个实际存在的 OBJ 或 GLB 文件。")
        elif not viewer.is_file():
            self.status.set("请选择 Castle Model Viewer 的可执行文件。")
        else:
            try:
                subprocess.Popen([str(viewer),path.resolve().as_uri()],cwd=viewer.parent)
            except OSError as error:
                self.status.set("无法启动预览器："+str(error))

    def open_model(self):
        name=filedialog.askopenfilename(parent=self.window,filetypes=[("三维模型","*.obj *.glb")])
        if name:
            self.add(Path(name))
            self.preview()

    def open_folder(self):
        path=self.selected()
        directory=path.parent if path else Path(self.destination.get())
        if directory.is_dir():
            os.startfile(directory)

    def delete_export(self):
        path=self.selected()
        target=self.owned.get(path)
        if not target or not target.exists() or target.is_symlink() or not target.name.startswith("PlayHome-"):
            self.status.set("请选择本工作台生成的导出。")
            return
        if not messagebox.askyesno("移到回收区",f"将整个导出移到同目录的回收区？\n{target}",parent=self.window):
            return
        try:
            moved=recycle(target)
        except OSError as error:
            self.status.set(str(error))
            return
        for i in range(len(self.files)-1,-1,-1):
            if self.owned.get(self.files[i])==target:
                self.owned.pop(self.files[i],None)
                self.files.pop(i)
                self.list.delete(i)
        self.save()
        self.status.set("已移到 "+str(moved))


if __name__=="__main__":
    if "--selfcheck" in sys.argv:
        result={"probe":(RES/"probe/CharacterBridgeProbe.dll").is_file(),
                "converter":(RES/"convert_glb.py").is_file(),"rig":(RES/"rig.py").is_file()}
        window=tk.Tk();window.withdraw()
        app=Workbench(window);window.update_idletasks();app.close()
        result["gui"]=True
        Path(sys.argv[sys.argv.index("--selfcheck")+1]).write_text(json.dumps(result),encoding="utf8")
        if not all(result.values()):raise SystemExit(1)
    else:
        window=tk.Tk()
        Workbench(window)
        window.mainloop()
