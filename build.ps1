param([switch]$SkipInstaller, [switch]$SkipTests)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler = Join-Path $framework 'csc.exe'
    function Invoke-Compiler {
        & $compiler /nologo /platform:x64 /optimize+ /utf8output /warnaserror+ /codepage:65001 /r:System.Security.dll /r:System.Runtime.Serialization.dll @args src\Version.cs
        if ($LASTEXITCODE) { throw 'Compilation failed.' }
    }
    New-Item -ItemType Directory -Force -Path build,dist | Out-Null
    & ./tools/WireGuardNT.ps1
    & ./tools/Icon.ps1
    $desktop = @('src\Desktop\Updates\*.cs','/r:System.Net.Http.dll','/r:System.ServiceProcess.dll','/r:System.Xaml.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll',
        "/lib:$framework\WPF",'/r:PresentationCore.dll','/r:PresentationFramework.dll','/r:WindowsBase.dll',
        '/resource:src\Desktop\CountrySearch.ru.txt,CountrySearch.ru.txt',
        '/resource:src\Desktop\Updates\Updates.xaml,Updates.xaml',
        '/resource:src\Desktop\Main.xaml,Main.xaml','/resource:build\Emblem.png,Emblem.png',
        '/resource:build\WGSplit.ico,WGSplit.ico','/resource:build\Connected.ico,Connected.ico')
    & ./tools/Countries.ps1
    Invoke-Compiler /target:library '/resource:build\countries.bin,countries.bin' /out:build\WGSplit.Core.dll src\Core\*.cs
    Invoke-Compiler /target:exe /r:build\WGSplit.Core.dll /out:build\WGSplitBroker.exe /r:System.ServiceProcess.dll /r:Microsoft.CSharp.dll src\Service\*.cs src\Service\Routing\*.cs
    Invoke-Compiler /target:winexe /r:build\WGSplit.Core.dll /out:build\WGSplit.exe /win32icon:build\WGSplit.ico /win32manifest:src\Desktop\app.manifest @desktop src\Desktop\*.cs
    if (!$SkipTests) {
        Invoke-Compiler /target:exe /r:build\WGSplit.Core.dll /r:System.ServiceProcess.dll /out:build\WGSplit.Tests.exe /main:WGSplit.Tests @desktop src\Desktop\*.cs src\Service\*.cs src\Service\Routing\*.cs /r:Microsoft.CSharp.dll tests\*.cs
        & ./build\WGSplit.Tests.exe
        if ($LASTEXITCODE) { throw 'Tests failed.' }
    }
    if (!$SkipInstaller) { & ./installer/Package.ps1 }
} finally { Pop-Location }
