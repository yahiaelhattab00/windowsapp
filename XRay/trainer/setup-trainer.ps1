# Sets up Hataba's trainer on this PC: a private copy of Python + PyTorch (CPU), about 400 MB.
# Nothing else on the PC is changed. Run again any time to repair it.
param([string]$Target = "$env:LOCALAPPDATA\ElhattabXRay\trainer")
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$Host.UI.RawUI.WindowTitle = "Hataba's trainer - setting up"
function Step($t) { Write-Host ""; Write-Host "== $t" -ForegroundColor Yellow }
try {
  Write-Host "Setting up Hataba's trainer in $Target"
  Write-Host "It downloads about 400 MB once and takes 5-15 minutes. Keep this window open."
  New-Item -ItemType Directory -Force $Target | Out-Null
  $py = Join-Path $Target 'python\tools\python.exe'
  if (-not (Test-Path $py)) {
    Step "Downloading Python 3.12 (private copy)"
    $pkg = Join-Path $env:TEMP 'hataba-python.zip'
    Invoke-WebRequest 'https://www.nuget.org/api/v2/package/python/3.12.8' -OutFile $pkg -UseBasicParsing
    Expand-Archive $pkg (Join-Path $Target 'python') -Force
    Remove-Item $pkg -ErrorAction SilentlyContinue
  }
  if (-not (Test-Path $py)) { throw "Python did not unpack" }
  Step "Getting pip"
  & $py -m ensurepip --upgrade 2>$null | Out-Null
  & $py -m pip install --upgrade pip --no-warn-script-location
  if ($LASTEXITCODE) { throw "pip failed" }
  Step "Downloading PyTorch (CPU) - the big part"
  & $py -m pip install torch torchvision --index-url https://download.pytorch.org/whl/cpu --no-warn-script-location
  if ($LASTEXITCODE) { throw "PyTorch did not install" }
  Step "Downloading the rest"
  & $py -m pip install pillow numpy onnx onnxscript onnxruntime --no-warn-script-location
  if ($LASTEXITCODE) { throw "Packages did not install" }
  Step "Downloading the starting network"
  & $py -c "import torchvision; torchvision.models.mobilenet_v3_small(weights='DEFAULT'); print('ok')"
  if ($LASTEXITCODE) { throw "Could not get the starting network" }
  Set-Content (Join-Path $Target 'ready.txt') (Get-Date -Format s)
  Write-Host ""
  Write-Host "Done! Hataba can now train his brain on this PC." -ForegroundColor Green
} catch {
  Write-Host ""
  Write-Host ("Setup failed: " + $_) -ForegroundColor Red
  Write-Host "Check the internet connection and run it again from Settings > Hataba."
}
Read-Host "Press Enter to close"
