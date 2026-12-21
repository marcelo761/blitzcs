Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 20, 24, 36
Cls
TFormFilter 0
img1 = CreateImage(40, 24)
SetBuffer ImageBuffer(img1)
Color 255, 60, 60
Rect 0, 0, 40, 24, 1
Color 255, 255, 0
Rect 2, 2, 12, 12, 1
SetBuffer BackBuffer()
MidHandle img1
img2 = CopyImage(img1)
RotateImage img2, 45
DrawImage img2, 70, 70
img3 = CopyImage(img1)
RotateImage img3, 90
DrawImage img3, 160, 70
img4 = CopyImage(img1)
RotateImage img4, 180
DrawImage img4, 250, 70
TFormFilter 1
img5 = CopyImage(img1)
RotateImage img5, -30
DrawImage img5, 115, 175
img6 = CopyImage(img1)
RotateImage img6, 33
DrawImage img6, 225, 175
FreeImage img1 : FreeImage img2 : FreeImage img3
FreeImage img4 : FreeImage img5 : FreeImage img6
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
