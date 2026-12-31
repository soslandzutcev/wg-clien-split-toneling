param([string]$Destination)
Add-Type -AssemblyName System.Drawing
$bitmap = New-Object Drawing.Bitmap 64,64
$canvas = [Drawing.Graphics]::FromImage($bitmap)
$canvas.SmoothingMode = 'AntiAlias'
$navy = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(17,43,71))
$pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(101,229,197)),5
$pen.StartCap = $pen.EndCap = 'Round'
$canvas.FillEllipse($navy, 0, 0, 64, 64)
$canvas.DrawLine($pen, 19, 47, 19, 25)
$canvas.DrawArc($pen, 19, 18, 14, 14, 180, 90)
$canvas.DrawLine($pen, 26, 18, 44, 18)
$canvas.DrawLine($pen, 19, 36, 44, 36)
$canvas.DrawLine($pen, 37, 29, 44, 36)
$canvas.DrawLine($pen, 37, 43, 44, 36)
$png = New-Object IO.MemoryStream
$bitmap.Save($png, [Drawing.Imaging.ImageFormat]::Png)
$stream = New-Object IO.BinaryWriter ([IO.File]::Create($Destination))
try {
    $stream.Write([byte[]](0,0,1,0,1,0,64,64,0,0,1,0,32,0))
    $stream.Write([int]$png.Length)
    $stream.Write([int]22)
    $stream.Write($png.ToArray())
} finally {
    $stream.Dispose()
    $png.Dispose()
    $bitmap.Dispose()
    $canvas.Dispose()
    $pen.Dispose()
    $navy.Dispose()
}
