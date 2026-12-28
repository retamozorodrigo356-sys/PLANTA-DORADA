Set fso = CreateObject("Scripting.FileSystemObject")
Set WshShell = CreateObject("WScript.Shell")
strPath = fso.GetParentFolderName(WScript.ScriptFullName)
relDll = strPath & "\src\InventarioMinero.WPF\bin\Release\net8.0-windows\InventarioMinero.WPF.dll"
If fso.FileExists(relDll) Then
    On Error Resume Next
    fso.CopyFile strPath & "\src\InventarioMinero.WPF\bin\Release\net8.0-windows\InventarioMinero.*.dll", strPath & "\Ejecutable\", True
    On Error GoTo 0
End If
WshShell.CurrentDirectory = strPath & "\Ejecutable"
WshShell.Run """" & strPath & "\Ejecutable\InventarioMinero.WPF.exe""", 1, False
