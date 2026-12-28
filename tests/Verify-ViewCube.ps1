param(
  [string]$MSBuild,
  [string]$SdkLib,
  [string]$Output
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$Output) { $Output = Join-Path $root 'out\interaction' }
if (!$SdkLib) { $SdkLib = Join-Path $root 'lib' }
if (!$MSBuild) {
  $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
  $MSBuild = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\amd64\MSBuild.exe' |
    Select-Object -First 1
}
if (!$MSBuild -or !(Test-Path -LiteralPath $MSBuild)) { throw 'MSBuild x64 is required' }
foreach ($file in 'Renga.NET8.PluginUtility.dll','RengaCOMAPI.tlb') {
  if (!(Test-Path -LiteralPath (Join-Path $SdkLib $file))) { throw "Missing $file in $SdkLib" }
}
$flags = @('/nologo','/restore','/m:1','/nr:false','/p:Configuration=Release','/p:Platform=x64',
           '/p:UseSharedCompilation=false','/p:RengaPluginDeployDir=','/v:minimal',
           "/p:RengaSdkLib=$($SdkLib.TrimEnd('\'))/", "/p:RestoreSources=$SdkLib")
Push-Location $root
try {
  # WPF, COM import and Obfuscar use the local SDK and cached NuGet packages.
  & $MSBuild 'src\ViewCubeOverlay\ViewCubeOverlay.csproj' @flags /t:Rebuild
  if ($LASTEXITCODE) { throw "Release build failed ($LASTEXITCODE)" }
  $plugin = Join-Path $root 'bin\Release\ViewCubeOverlay'
  $binary = Join-Path $plugin 'ViewCubeOverlay.dll'
  $hash = (Get-FileHash -LiteralPath $binary).Hash
  Write-Output "Release SHA256 $hash"
  foreach ($kind in 'Smoke','Contracts','Interaction') {
    $name = "ViewCubeOverlay.$kind"
    & $MSBuild "tests\$name\$name.csproj" @flags
    if ($LASTEXITCODE) { throw "$kind build failed ($LASTEXITCODE)" }
    $test = Join-Path $root "tests\$name\bin\x64\Release\net8.0-windows"
    if ((Get-FileHash -LiteralPath (Join-Path $test 'ViewCubeOverlay.dll')).Hash -ne $hash) {
      throw "Stale plugin in $test"
    }
    $exe = Join-Path $test "$name.exe"
    switch ($kind) {
      'Smoke' { & $exe (Join-Path $plugin 'ViewCubeOverlay.rndesc') }
      'Contracts' { & $exe }
      'Interaction' { & $exe $Output }
    }
    if ($LASTEXITCODE) { throw "$kind failed ($LASTEXITCODE)" }
  }
  Write-Output 'PASS: Release, Smoke, Contracts, Interaction'
} finally {
  Pop-Location
}
