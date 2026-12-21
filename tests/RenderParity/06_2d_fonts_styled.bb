Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 18, 22, 30
Cls
f1 = LoadFont("Arial", 18, 0, 0, 0)
f2 = LoadFont("Arial", 20, 1, 0, 0)
f3 = LoadFont("Courier New", 16, 0, 1, 0)
f4 = LoadFont("Arial", 16, 0, 0, 1)
SetFont f1
Color 255, 255, 255
Text 10, 12, "Arial 18 Regular"
SetFont f2
Color 255, 200, 60
Text 10, 48, "Arial 20 Bold"
SetFont f3
Color 100, 255, 160
Text 10, 92, "Courier 16 Italic"
SetFont f4
Color 120, 200, 255
Text 10, 130, "Arial 16 Underline"
Color 255, 100, 180
Rect 10, 170, StringWidth("Measure"), FontHeight(), 0
Text 10, 170, "Measure"
FreeFont f1
FreeFont f2
FreeFont f3
FreeFont f4
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
