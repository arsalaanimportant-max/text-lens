$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$output = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Path $output -Force | Out-Null
$references = @(
    'System.Core.dll', 'System.Drawing.dll', 'System.Net.Http.dll', 'System.Security.dll',
    'System.Web.Extensions.dll', 'System.Windows.Forms.dll', 'System.Xaml.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'WPF\WindowsBase.dll',
    'WPF\UIAutomationClient.dll', 'WPF\UIAutomationTypes.dll'
)
$arguments = @('/nologo', '/target:winexe', '/optimize+', '/utf8output', '/codepage:65001',
    "/out:$output\Text Lens.exe", "/win32manifest:$PSScriptRoot\TextLens.manifest")
$arguments += $references | ForEach-Object { "/reference:$framework\$_" }
$arguments += Get-ChildItem (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName
& (Join-Path $framework 'csc.exe') @arguments
if ($LASTEXITCODE -ne 0) { throw "Text Lens failed to build ($LASTEXITCODE)." }
