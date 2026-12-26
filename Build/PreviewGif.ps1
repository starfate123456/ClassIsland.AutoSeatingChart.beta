#requires -Version 7.2
param([Parameter(Mandatory)][string]$Results,[Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference='Stop'
$tests=[IO.Path]::GetFullPath($Results)
Add-Type -AssemblyName PresentationCore
$dir=Join-Path $tests 'frames'
$gif=[IO.Path]::GetFullPath($OutputFile)
$colors=[System.Collections.Generic.List[System.Windows.Media.Color]]::new()
foreach ($p in @(@(23,47,73,255,255,255),@(36,94,182,255,255,255),@(23,47,73,242,246,251),@(36,94,182,223,235,255),@(142,178,209,173,200,213),@(173,200,213,148,189,183),@(223,238,255,242,247,255),@(242,247,255,225,238,239),@(207,222,242,255,255,255))){
 for($i=0;$i -le 27;$i++){
  [byte[]]$channels=foreach($j in 0,1,2){ [byte][math]::Round(($p[$j]*(27-$i)+$p[$j+3]*$i)/27)}
  $colors.Add([System.Windows.Media.Color]::FromRgb($channels[0],$channels[1],$channels[2]))
 }
}
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
public static class ChartPalette {
    private static Dictionary<int,byte> colors=new Dictionary<int,byte>();
    public static byte[] Map(byte[] source, byte[] palette){
        var output=new byte[source.Length/4];
        for(int i=0;i<output.Length;i++){
            int k=4*i;
            int r=source[k+2],g=source[k+1],b=source[k];
            int key=(r<<16)+(g<<8)+b;
            if(!colors.TryGetValue(key,out var found)){
                int best=int.MaxValue;
                for(int j=0;j<palette.Length;j+=3){
                    int x=palette[j]-r,y=palette[j+1]-g,z=palette[j+2]-b;
                    int distance=x*x+2*y*y+z*z;
                    if(distance<best){best=distance;found=(byte)(j/3);if(distance==0)break;}
                }
                colors[key]=found;
            }
            output[i]=found;
        }
        return output;
    }
}
'@
[byte[]]$rgb=foreach($c in $colors){$c.R;$c.G;$c.B}
$palette=[System.Windows.Media.Imaging.BitmapPalette]::new($colors)
$encoder = New-Object System.Windows.Media.Imaging.GifBitmapEncoder
$back=15..1 | ForEach-Object {[int][Math]::Round($_*23/16)}
foreach ($n in (@(0..23)+@($back))){
 $srcFrame=[System.Windows.Media.Imaging.BitmapFrame]::Create([Uri](Join-Path $dir ('frame'+$n.ToString('00')+'.png')),[System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,[System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
 $bgra=[System.Windows.Media.Imaging.FormatConvertedBitmap]::new($srcFrame,[System.Windows.Media.PixelFormats]::Bgra32,$null,0)
 $height=$srcFrame.PixelHeight
 $pixels=[byte[]]::new(900*$height*4)
 $bgra.CopyPixels($pixels,(900*4),0)
 $indices=[ChartPalette]::Map($pixels,$rgb)
 $indexed=[System.Windows.Media.Imaging.BitmapSource]::Create(900,$height,96,96,[System.Windows.Media.PixelFormats]::Indexed8,$palette,$indices,900)
 $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($indexed))
}
$buffer=[IO.MemoryStream]::new();$encoder.Save($buffer);$b=$buffer.ToArray();$buffer.Dispose()
$start=13;if($b[10]-band 128){$start+=3*(2 -shl ($b[10]-band 7))}
$loop=[byte[]]@(33,255,11)+[Text.Encoding]::ASCII.GetBytes("NETSCAPE2.0")+[byte[]]@(3,1,0,0,0)
$stream=[IO.File]::Create($gif);try{$stream.Write($b,0,$start);$stream.Write($loop,0,$loop.Length)
 $i=$start;$frame=0
 while($b[$i] -ne 59){
  if ($b[$i] -ne 44){throw "Unknown block at $i"}
  $delay=if ($frame -eq 0){110}elseif($frame -eq 23){168}else{2}
  $gce=[byte[]]@(33,249,4,4,$delay,0,0,0)
  $stream.Write($gce,0,$gce.Length)
  $blockStart=$i;$flags=$b[$i+9];$i+=10
  if($flags -band 128){$i+=3*(2 -shl ($flags -band 7))}
  $i++
  while($b[$i] -ne 0){$i+=1+$b[$i]}
  $i++
  $stream.Write($b,$blockStart,$i-$blockStart)
  $frame++
 }
 $stream.WriteByte(59)
 if($frame -ne 39){throw "Invalid number of frames"}
}finally{$stream.Dispose()}
$decoder=[System.Windows.Media.Imaging.GifBitmapDecoder]::new([uri]$gif,[System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,[System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
if ($decoder.Frames.Count -ne 39 -or $decoder.Frames[23].Metadata.GetQuery('/grctlext/Delay') -ne 168){throw 'GIF invalid'}
(Get-Item $gif).Length
foreach($n in 2,4,11,23){
 $png=New-Object System.Windows.Media.Imaging.PngBitmapEncoder
 $png.Frames.Add($decoder.Frames[$n]);$stream=[IO.File]::Create("$dir\decoded$n.png");try{$png.Save($stream)}finally{$stream.Dispose()}
}
