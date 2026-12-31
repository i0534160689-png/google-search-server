$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$dist = Join-Path $root 'dist'
$portable = Join-Path $dist 'Ktav-Offline'
if (Test-Path $portable) { Remove-Item -Recurse -Force $portable }
New-Item -ItemType Directory -Path $portable -Force | Out-Null

function Get-ModelItem([string]$repo,[string]$name,[string]$hash,[string]$remoteName = '') {
    if (!$remoteName) { $remoteName = $name }
    $path = Join-Path $root "model/$name"
    if (!(Test-Path $path) -or ((Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hash)) {
        & curl.exe --fail --location --retry 3 --output $path "https://huggingface.co/$repo/resolve/main/$remoteName"
        if ($LASTEXITCODE -ne 0) { throw "Failed to download $name" }
    }
    if ((Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hash) { throw "SHA256 mismatch: $name" }
}
Get-ModelItem 'HeOCR/heocr-reader-handwriting' 'heocr-reader-handwriting-v1.4.onnx' '8cc46e527735330b49ecd077235fa64080e9d6f4cd039c26c8a466969f3e9d9f'
Get-ModelItem 'HeOCR/heocr-reader-handwriting-experimental' 'heocr-reader-handwriting-experimental-v0.1.onnx' 'e4295bce05208708bb98279e9e77ca12dcc508d9e14b8505511e834b36d30c8a'
Get-ModelItem 'HeOCR/heocr-reader-handwriting' 'heocr_lines_handwriting.alphabet.json' 'd00ffb524423761a8aebeccce8be07ecda30cedbfb198c4b89428ef2526f5668'
Get-ModelItem 'HeOCR/heocr-reader-handwriting' 'heocr_lines_handwriting.priors.json.gz' '5d68e8035eed29985d57ce0ee7a6382851083e25cd6a689ac648f0cfabd2e4cc'

Get-ModelItem 'cyttic/hebrew-ocr-android' 'cyttic-line-large-int8.onnx' '998c679260f9f271a2f765eb5831111dc9d5450edb2d960423836a3a3360a7a7' 'line_large_int8.onnx'
Get-ModelItem 'cyttic/hebrew-ocr-android' 'cyttic-charset.json' '24f940040060ad58bd4fa01222b13c7f4ada725566888dc03ed9ad82e02c7bf7' 'charset.json'
Get-ModelItem 'cyttic/exp35-htr-large' 'cyttic-heb-char6-kn.npz' 'c08247a90a86b322861daca6b9f270b0f625a87e803d01e21536b95adcd2308a' 'lm/heb_char6_kn.npz'

# Python is a build-time tool only; the generated model is read by C# at runtime.
python scripts/build-torah-lm.py model/torah-ngram.bin
if ($LASTEXITCODE -ne 0) { throw "Torah language model generation failed" }
if ((Get-FileHash model/torah-ngram.bin -Algorithm SHA256).Hash.ToLowerInvariant() -ne "3a4dadb4698e10fa7d39e3026b8ab25557ec43b61ab18a011f3909985d4c3932") { throw "Torah language model checksum mismatch" }

dotnet publish app/Ktav.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o $portable
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
Get-ChildItem $portable -Filter '*.lib' -File | Remove-Item -Force

# Bundle the Microsoft release C++ CRT from Visual Studio's redistributable directory.
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1
if (!$vs) { throw "Visual Studio with x64 C++ build tools is required." }
$redist = Join-Path $vs 'VC/Redist/MSVC'
$crt = Get-ChildItem $redist -Directory | Where-Object { $_.Name -match '^\d+\.\d+' } | Sort-Object { [version]$_.Name } -Descending | ForEach-Object {
    Get-ChildItem (Join-Path $_.FullName 'x64') -Directory -Filter 'Microsoft.VC*.CRT' -ErrorAction SilentlyContinue
} | Select-Object -First 1
if (!$crt) { throw "Could not find x64 redistributable Microsoft CRT." }
Copy-Item (Join-Path $crt.FullName '*.dll') $portable -Force
foreach ($dll in @('vcruntime140.dll','vcruntime140_1.dll','msvcp140.dll','msvcp140_1.dll')) {
    if (!(Test-Path (Join-Path $portable $dll))) { throw "Missing $dll" }
}

# Preserve notices required by the bundled runtime packages.
$licenses = Join-Path $portable 'licenses'
New-Item -ItemType Directory -Path $licenses -Force | Out-Null
Copy-Item 'licenses/*' $licenses
$nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
function Latest-Package([string]$name) {
    Get-ChildItem (Join-Path $nuget $name) -Directory | Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
}
$ort = Join-Path $nuget 'microsoft.ml.onnxruntime/1.23.2'
Copy-Item (Join-Path $ort 'LICENSE') (Join-Path $licenses 'ONNXRuntime-LICENSE.txt')
Copy-Item (Join-Path $ort 'ThirdPartyNotices.txt') (Join-Path $licenses 'ONNXRuntime-ThirdPartyNotices.txt')
$net = Latest-Package 'microsoft.netcore.app.runtime.win-x64'
$desktop = Latest-Package 'microsoft.windowsdesktop.app.runtime.win-x64'
Copy-Item (Join-Path $net.FullName 'LICENSE.TXT') (Join-Path $licenses 'DotNET-LICENSE.txt')
Copy-Item (Join-Path $net.FullName 'THIRD-PARTY-NOTICES.TXT') (Join-Path $licenses 'DotNET-ThirdPartyNotices.txt')
Copy-Item (Join-Path $desktop.FullName 'LICENSE') (Join-Path $licenses 'WindowsDesktop-LICENSE.txt')
Copy-Item README-HE.txt,TEST-REPORT.txt,Check-Offline.cmd $portable

# Run the actual Windows executable, loading all three packaged models with no UI and emitting Word.
$testPath = Join-Path $dist 'windows-smoke.txt'
Remove-Item $testPath -ErrorAction SilentlyContinue
$exe = Join-Path $portable 'Ktav.exe'
$process = Start-Process -FilePath $exe -ArgumentList @('--ci-test',('"{0}"' -f $testPath)) -PassThru
if (!$process.WaitForExit(180000)) { $process.Kill(); throw "Windows smoke test timed out" }
if (Test-Path $testPath) { Get-Content $testPath }
if ($process.ExitCode -ne 0 -or !(Test-Path $testPath) -or (Get-Content $testPath -Raw) -notmatch '^PASS:') { throw "Windows smoke test failed" }
if (!(Test-Path ([IO.Path]::ChangeExtension($testPath,'.docx')))) { throw 'Word export not found' }
Copy-Item $testPath (Join-Path $portable 'WINDOWS-SMOKE-TEST.txt')

$zip = Join-Path $dist 'Ktav-Offline-Windows-x64.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $portable -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path "$zip.sha256" -Value "$hash  Ktav-Offline-Windows-x64.zip" -Encoding ascii
Write-Host "Release archive: $zip"
