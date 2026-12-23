Set shell = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
base = fso.GetParentFolderName(WScript.ScriptFullName)
exe = base & "\Inky.exe"
If Not fso.FileExists(exe) Then
  MsgBox "Inky.exe not found. Run scripts\build.bat first. Looked in " & base, 16, "Inky"
  WScript.Quit 1
End If
args = Chr(34) & exe & Chr(34) & " --hidden"
shell.Run args, 1, False
