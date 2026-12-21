Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 18, 18, 30
Cls
src = CreateImage(32, 24)
SetBuffer ImageBuffer(src)
Color 40, 200, 120
Rect 0, 0, 32, 24, 1
Color 255, 80, 40
Rect 0, 0, 16, 12, 1
Color 80, 140, 255
Rect 16, 12, 16, 12, 1
SetBuffer BackBuffer()
TFormFilter 0
a = CopyImage(src)
ScaleImage a, 2.0, 2.0
DrawImage a, 20, 20
b = CopyImage(src)
ResizeImage b, 80, 40
DrawImage b, 110, 20
c = CopyImage(src)
ScaleImage c, -2.0, 2.0
DrawImage c, 220, 20
d = CopyImage(src)
ResizeImage d, 64, -48
DrawImage d, 20, 120
e = CopyImage(src)
ResizeImage e, 96, 60
DrawImage e, 140, 120
FreeImage src : FreeImage a : FreeImage b
FreeImage c : FreeImage d : FreeImage e
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
