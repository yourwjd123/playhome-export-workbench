from pathlib import Path
import subprocess,sys,venv
root=Path(__file__).resolve().parent
if sys.version_info<(3,10):raise SystemExit("Please install Python 3.10+ with Tcl/Tk support.")
python=root/".venv/Scripts/python.exe"
if not python.exists():venv.create(root/".venv",with_pip=True)
r=subprocess.run([str(python),"-c","import PIL,tkinter"])
if r.returncode:subprocess.run([str(python),"-m","pip","install","-r",str(root/"requirements.txt")],check=True)
raise SystemExit(subprocess.call([str(python),str(root/"workbench.py")]))
