param([string]$OutputDirectory = "$PSScriptRoot\build")
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..\..").Path
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$framework\WPF"
$metadata = (Get-ChildItem -Path "${env:ProgramFiles(x86)}\Windows Kits\10\UnionMetadata\10.*\Windows.winmd" -ErrorAction SilentlyContinue |
  Sort-Object {
    try { [version]$_.Directory.Name } catch { [version]'0.0.0.0' }
  } -Descending |
  Select-Object -First 1).FullName
if(!$metadata){throw "Windows 10 or 11 SDK metadata is required."}
$speechItem = Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Speech" -Filter System.Speech.dll -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
if(!$speechItem -or !$speechItem.FullName){throw "System.Speech.dll is required."}
$speech = $speechItem.FullName
$build = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Drawing
if(-not ('PagatiIconNative' -as [type])){
  Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PagatiIconNative {
  [DllImport("user32.dll", SetLastError = true)]
  public static extern bool DestroyIcon(IntPtr hIcon);
}
'@ -ErrorAction Stop
}
$zipPath = "$build\engine-$([guid]::NewGuid()).zip"
try {
  $archive = [IO.Compression.ZipFile]::Open($zipPath,'Create')
  try {
    $base = "$root\src\"
    foreach($item in Get-ChildItem -LiteralPath "$base\freefall" -Recurse -File -Filter '*.py') {
      $name=$item.FullName.Substring($base.Length).Replace('\','/')
      [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$item.FullName,$name) | Out-Null
    }
  } finally {$archive.Dispose()}
  $bmp=New-Object Drawing.Bitmap 128,128
  $g=$null
  $navy=$null
  $round=$null
  $handle=[IntPtr]::Zero
  $ico=$null
  $stream=$null
  try {
    $g=[Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform(0.5,0.5)
    $navy=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#050938'))
    $round=[Drawing.Drawing2D.GraphicsPath]::new()
    $round.AddArc(0,0,104,104,180,90)
    $round.AddArc(152,0,104,104,270,90)
    $round.AddArc(152,152,104,104,0,90)
    $round.AddArc(0,152,104,104,90,90)
    $round.CloseFigure()
    $g.FillPath($navy,$round)
    $bird=[xml](Get-Content -LiteralPath "$PSScriptRoot\PagatiDive.svg" -Raw -Encoding UTF8)
    foreach($path in $bird.svg.path){
      $gradient=$bird.svg.defs.linearGradient | Where-Object {$path.fill -eq ('url(#'+$_.id+')')}
      $coords=[regex]::Matches($path.d,'[0-9]+') | ForEach-Object {[int]$_.Value}
      $part=[Drawing.Drawing2D.GraphicsPath]::new()
      $brush=$null
      try {
        $n=2
        foreach($segment in [regex]::Matches($path.d,'[CL]')){
          if ($segment.Value -eq 'C'){
              $part.AddBezier($coords[$n-2],$coords[$n-1],$coords[$n],$coords[$n+1],$coords[$n+2],$coords[$n+3],$coords[$n+4],$coords[$n+5])
              $n+=6
          }else{
              $part.AddLine($coords[$n-2],$coords[$n-1],$coords[$n],$coords[$n+1])
              $n+=2
          }
        }
        $part.CloseFigure()
        $brush=[Drawing.Drawing2D.LinearGradientBrush]::new($part.GetBounds(),[Drawing.ColorTranslator]::FromHtml($gradient.stop[0].'stop-color'),[Drawing.ColorTranslator]::FromHtml($gradient.stop[-1].'stop-color'),[single]42)
        $g.FillPath($brush,$part)
      } finally {
        if($brush){$brush.Dispose()}
        $part.Dispose()
      }
    }
    $handle=$bmp.GetHicon()
    $ico=[Drawing.Icon]::FromHandle($handle)
    $stream=[System.IO.File]::Create("$build\plane.ico")
    $ico.Save($stream)
  } finally {
    if($stream){$stream.Dispose()}
    if($ico){$ico.Dispose()}
    if($handle -ne [IntPtr]::Zero){[PagatiIconNative]::DestroyIcon($handle) | Out-Null}
    if($round){$round.Dispose()}
    if($navy){$navy.Dispose()}
    if($g){$g.Dispose()}
    $bmp.Dispose()
  }
  & "$framework\csc.exe" /nologo /optimize+ /platform:x64 /target:winexe /codepage:65001 "/out:$build\PagatiDive.exe" "/win32icon:$build\plane.ico" "/resource:$zipPath,brain.zip" "/resource:$build\plane.ico,plane.ico" "/resource:$PSScriptRoot\Main.xaml,Main.xaml" "/resource:$root\LICENSE,LICENSE" "/reference:$wpf\PresentationFramework.dll" "/reference:$wpf\PresentationCore.dll" "/reference:$wpf\WindowsBase.dll" "/reference:$speech" /reference:System.Xaml.dll "/reference:$metadata" "/reference:$framework\System.Runtime.WindowsRuntime.dll" "/reference:$framework\System.Runtime.dll" "/reference:$framework\System.Runtime.InteropServices.WindowsRuntime.dll" "/reference:$framework\System.Security.dll" /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Xml.dll "$PSScriptRoot\App.cs" "$PSScriptRoot\AccessibleControls.cs" "$PSScriptRoot\Engine.cs" "$PSScriptRoot\Voice.cs" "$PSScriptRoot\Model.cs" /reference:System.Drawing.dll "$PSScriptRoot\Vision.cs" "$PSScriptRoot\Desktop.cs" "$PSScriptRoot\Dock.cs" "$PSScriptRoot\WindowTarget.cs" /reference:System.Windows.Forms.dll "$PSScriptRoot\Checks.cs" "$PSScriptRoot\Pulse.cs" "$PSScriptRoot\Precision.cs" "$PSScriptRoot\Keyboard.cs" "$PSScriptRoot\Controls.cs" "$PSScriptRoot\PrecisionChecks.cs" "$PSScriptRoot\Live.cs" "$PSScriptRoot\LiveTurns.cs" "$PSScriptRoot\StreamChecks.cs" "$PSScriptRoot\StreamPanel.cs" "$PSScriptRoot\Audio.cs" "$PSScriptRoot\Effects.cs" "$PSScriptRoot\Config.cs" "$PSScriptRoot\Memory.cs" "$PSScriptRoot\DocsOcr.cs" "/reference:$wpf\UIAutomationClient.dll" "/reference:$wpf\UIAutomationTypes.dll"
  $compileExit = $LASTEXITCODE
  if ($compileExit -ne 0) { throw 'Compilation failed' }
} finally {
  if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force -ErrorAction SilentlyContinue }
}
Write-Output "$build\PagatiDive.exe"
