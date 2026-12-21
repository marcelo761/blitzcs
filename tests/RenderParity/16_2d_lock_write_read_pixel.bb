Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 0, 0, 0
Cls
LockBuffer BackBuffer()
For y = 0 To 239
    For x = 0 To 319
        r = (x * 255) / 319
        g = (y * 255) / 239
        b = ((x Xor y) And 255)
        WritePixelFast x, y, ($FF000000 Or (r Shl 16) Or (g Shl 8) Or b)
    Next
Next
p = ReadPixelFast(100, 80)
UnlockBuffer BackBuffer()
WritePixel 20, 20, $FFFF00FF
WritePixel -5, 10, $FF00FFFF
q = ReadPixel(20, 20)
Color (p Shr 16) And 255, (p Shr 8) And 255, p And 255
Rect 200, 20, 60, 60, 1
Color (q Shr 16) And 255, (q Shr 8) And 255, q And 255
Rect 200, 100, 60, 60, 1
CopyPixel 100, 80, BackBuffer(), 20, 180, BackBuffer()
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
