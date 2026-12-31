Invoke-Compiler /target:exe /out:build\Branding.exe "/lib:$framework\WPF" /r:WindowsBase.dll /r:PresentationCore.dll /r:System.Xaml.dll tools\Branding.cs
& .\build\Branding.exe
if ($LASTEXITCODE) { throw 'Failed to render the application and installer artwork.' }
