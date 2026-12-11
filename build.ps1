$ErrorActionPreference  = 'Stop'
$projectDir             = Split-Path -Parent $MyInvocation.MyCommand.Path
$compiler               = 'C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
#$compiler              = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$assemblyInfo           = Join-Path $projectDir 'AssemblyInfo.cs'
$componentInstaller     = Join-Path $projectDir 'ComponentInstaller.cs'
$darkmode               = Join-Path $projectDir 'DarkMode\src\DarkModeForms\DarkModeCS.cs'
$flatcontrols           = Join-Path $projectDir 'DarkMode\src\DarkModeForms\DarkControls\*.cs'
$downloadProgressParser = Join-Path $projectDir 'DownloadProgressParser.cs'
$program                = Join-Path $projectDir 'Program.cs'
$tests                  = Join-Path $projectDir 'Tests.cs'
$gui                    = Join-Path $projectDir 'yt-dlp-gui.exe'
$testExe                = Join-Path $projectDir 'argument-tests.exe'

cls
if (-not (Test-Path -LiteralPath $compiler    )) { throw 'The .NET Framework C# compiler was not found.' }
if (      Test-Path -LiteralPath $gui          ) { del $gui     }
if (      Test-Path -LiteralPath $testExe      ) { del $testExe }
if (      Test-Path -LiteralPath $assemblyInfo ) { ls $assemblyInfo -File | ForEach-Object { $_.IsReadOnly = $false }; }

$buildDate = (Get-Date).ToString('yyyy.MMdd')
$buildTime = (Get-Date).ToString('yyyy.MMdd.HHmm')

'#region Namespace Dependencies'                                                                    | Out-File         AssemblyInfo.cs
'using System.Reflection;'                                                                          | Out-File -Append AssemblyInfo.cs
'#endregion /* Namespace Dependencies */'                                                           | Out-File -Append AssemblyInfo.cs
''                                                                                                  | Out-File -Append AssemblyInfo.cs
'#region Assembly Information'                                                                      | Out-File -Append AssemblyInfo.cs
'// 程序集的相關信息，修改以下特性値以更新程序集的關聯信息'                                              | Out-File -Append AssemblyInfo.cs
'[assembly: AssemblyProduct("yt-dlp-gui")]'                                                         | Out-File -Append AssemblyInfo.cs
'[assembly: AssemblyCopyright("MIT License")]'                                                      | Out-File -Append AssemblyInfo.cs
'[assembly: AssemblyTitle("yt-dlp Portable Lightweight GUI (Recommended for Windows 10/11 x64)")]'  | Out-File -Append AssemblyInfo.cs
'[assembly: AssemblyDescription("https://github.com/linblank/yt-dlp-gui-for-beginners")]'           | Out-File -Append AssemblyInfo.cs
'// 程序集的版本信息'                                                                                | Out-File -Append AssemblyInfo.cs
'[assembly: AssemblyFileVersion("0.6.4")]'                                                          | Out-File -Append AssemblyInfo.cs
'[assembly: AssemblyInformationalVersion("' + $buildDate +'")]'                                     | Out-File -Append AssemblyInfo.cs
'[assembly: AssemblyMetadata("BuildTime", "' + $buildTime + '")]'                                   | Out-File -Append AssemblyInfo.cs
'[assembly: AssemblyVersion("0.6.*")]'                                                              | Out-File -Append AssemblyInfo.cs
'#endregion /* Assembly Information */'                                                             | Out-File -Append AssemblyInfo.cs


#https://github.com/yt-dlp/yt-dlp/blob/master/devscripts/logo.ico
#$compiler /langversion:?
#$compiler /resource:logo.ico,logo.ico ：表示把 logo.ico 作爲嵌入資源加入到 EXE 中，資源名稱也叫logo.ico
& $compiler /nologo /target:winexe /define:__DARK_THEME_SUPPORTED__  /optimize /resource:yt-dlp.ico,yt-dlp.ico /win32icon:yt-dlp.ico  "/out:$gui"     /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll $assemblyInfo $componentInstaller $darkmode $downloadProgressParser $flatcontrols $program
if ($LASTEXITCODE -ne 0) { throw 'GUI compilation failed.' }


& $compiler /nologo /target:exe /define:__DARK_THEME_SUPPORTED__ /main:YtDlpGuiMvp.ArgumentTests  "/out:$testExe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll $combobox $componentInstaller $darkmode $downloadProgressParser $flatcontrols $program $tests
if ($LASTEXITCODE -ne 0) { throw 'Argument-test compilation failed.' }

& $testExe
if ($LASTEXITCODE -ne 0) { throw 'Argument tests failed.' }

Write-Host "Build complete: $gui"
Write-Host ""
#& $gui
