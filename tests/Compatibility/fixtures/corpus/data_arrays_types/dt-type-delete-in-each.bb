Type N
Field v%
End Type
For i=1 To 5
Local a.N=New N:a\v=i
Next
For x.N=Each N
If x\v=2 Or x\v=4 Then Delete x
Next
For x.N=Each N
Print x\v
Next
