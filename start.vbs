Set shell = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
base = fso.GetParentFolderName(WScript.ScriptFullName)
exe = base & "\Vizor.exe"
If Not fso.FileExists(exe) Then
  MsgBox "Vizor.exe not found. Run scripts\build.bat first. Looked in " & base, 16, "Vizor"
  WScript.Quit 1
End If
args = Chr(34) & exe & Chr(34) & " --hidden"
shell.Run args, 1, False
