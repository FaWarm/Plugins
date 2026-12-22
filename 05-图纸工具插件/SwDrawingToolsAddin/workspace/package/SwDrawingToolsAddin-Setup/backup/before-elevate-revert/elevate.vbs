' Silent UAC elevation helper for install.bat / uninstall.bat.
' wscript.exe is a GUI-subsystem host: it does NOT open a console window,
' so the command-prompt flashing seen on Win10 during self-elevation is gone.
' Win11 was never affected because its console host handles child powershell
' windows differently.
'
' Usage: wscript.exe "<dir>\files\elevate.vbs" "<full path to bat>" [args...]
Option Explicit

Dim sh, target, cmd, args, i

If WScript.Arguments.Count < 1 Then
  WScript.Quit 2
End If

target = WScript.Arguments(0)
cmd = """" & target & """"

If WScript.Arguments.Count > 1 Then
  args = ""
  For i = 1 To WScript.Arguments.Count - 1
    args = args & " " & WScript.Arguments(i)
  Next
  cmd = cmd & " " & args
End If

Set sh = CreateObject("Shell.Application")
' verb "runas" triggers the UAC prompt; window style 1 keeps the elevated
' install window visible so the user can read the progress and the pause.
' UAC cancellation surfaces as an automation error; translate it to exit 3
' so the batch caller can show the manual-admin fallback instead of failing
' silently.
On Error Resume Next
sh.ShellExecute "cmd.exe", "/c " & cmd, "", "runas", 1
If Err.Number <> 0 Then
  WScript.Quit 3
End If

WScript.Quit 0
