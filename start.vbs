Set shell = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
base = fso.GetParentFolderName(WScript.ScriptFullName)
exe = base & "\JevPalette.exe"
If Not fso.FileExists(exe) Then
  MsgBox "JevPalette.exe tidak ditemukan di " & base, 16, "Jev Palette"
  WScript.Quit 1
End If
args = Chr(34) & exe & Chr(34) & " --hidden"
shell.Run args, 1, False
