' BooruWare launcher - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
' Starts BooruWare without a console window.
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
sh.Run "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -STA -File """ & dir & "\BooruWare.ps1""", 0, False
