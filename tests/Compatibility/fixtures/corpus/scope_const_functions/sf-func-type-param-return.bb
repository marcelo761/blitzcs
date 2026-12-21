Type Box
Field v%
End Type
Function MakeBox.Box(v%)
Local b.Box=New Box
b\v=v
Return b
End Function
Function Unbox%(b.Box)
Return b\v
End Function
Print Unbox(MakeBox(42))
