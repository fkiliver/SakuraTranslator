param(
    [string]$Python = "python",
    [string]$Output = (Join-Path $PSScriptRoot "..\dist")
)
# Build both projects first. The application never uses a DLL from the selected game as its source.
$ErrorActionPreference = "Stop"
$Output = [IO.Path]::GetFullPath($Output)
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
$project = [xml](Get-Content -LiteralPath (Join-Path $root "SakuraTranslate\SakuraTranslate.csproj") -Raw)
$version = ($project.SelectSingleNode("//PropertyGroup/Version")).InnerText
if ($version -notmatch '^\d+\.\d+\.\d+(-[A-Za-z0-9.-]+)?$') { throw "Missing project version" }
$name = "SakuraTranslator-Assistant-v$version-win-x64"
$numeric = ($version.Split("-")[0] -replace "\.", ",") + ",0"
$outputFile = Join-Path $Output "$name.exe"
if (Test-Path -LiteralPath $outputFile) { throw "Output exists. Use a new output directory." }
$work = Join-Path ([IO.Path]::GetTempPath()) ("SakuraAssistant-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $work, $Output -Force | Out-Null
Push-Location $root
try {
    & $Python -c "import platform, sys, PyInstaller, fastapi, httpx, pydantic, tkinter, uvicorn; assert sys.platform == 'win32' and platform.machine().upper() in ('AMD64','X86_64') and sys.maxsize > 2**32"
    if ($LASTEXITCODE) { throw "Check Python x64, tkinter and build dependencies." }
    $metadata = Join-Path $work "version.txt"
    @"
VSVersionInfo(
  ffi=FixedFileInfo(filevers=($numeric), prodvers=($numeric), mask=0x3f, flags=0, OS=0x40004, fileType=1, subtype=0, date=(0,0)),
  kids=[
    StringFileInfo([StringTable('040904B0', [
      StringStruct('FileDescription', 'SakuraTranslator - Game Assistant'),
      StringStruct('FileVersion', '$version'),
      StringStruct('OriginalFilename', '$name.exe'),
      StringStruct('ProductName', 'SakuraTranslator'),
      StringStruct('ProductVersion', '$version')
    ])]),
    VarFileInfo([VarStruct('Translation',[1033,1200])])
  ])
"@ | Set-Content -Encoding ascii -LiteralPath $metadata
    $options = @("--onefile","--console","--noupx","--name",$name,"--version-file",$metadata,
                 "--specpath",$work,"--workpath",$work,"--distpath",$Output,
                 "--log-level","WARN","--collect-submodules","uvicorn")
    foreach ($target in @("Mono","IL2CPP")) {
        $build = if ($target -eq "Mono") { "Release/net3.5" } else { "IL2CPPRelease/net6.0" }
        $file = (Resolve-Path -LiteralPath "SakuraTranslate/bin/$build/SakuraTranslate.dll").Path
        $productVersion = (Get-Item -LiteralPath $file).VersionInfo.ProductVersion.Split("+")[0]
        if ($productVersion -ne $version) { throw "Rebuild $build for version $version." }
        $options += @("--add-data", "$file;$target")
    }
    # Include only the public UI assets, never a developer's local settings or package cache.
    foreach ($asset in @("app.js","desktop.js","desktop.css","index.html","ini.js","inspection.js",
                         "projects.js","projects.css","library.js","library.css","landscape.svg","model-profile.js","style.css",
                         "tools.js","tools.css","term-review.css","term-review.js","game-text.js")) {
        $file = (Resolve-Path -LiteralPath "configurator/$asset").Path
        $options += @("--add-data","$file;configurator")
    }
    & $Python -m PyInstaller @options assistant.py
    if ($LASTEXITCODE) { throw "Build failed. Diagnostics in $work." }
    Get-FileHash -Algorithm SHA256 -LiteralPath $outputFile
} finally {
    Pop-Location
}
