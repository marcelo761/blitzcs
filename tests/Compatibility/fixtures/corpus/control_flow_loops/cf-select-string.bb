For i=1 To 4
Local s$=""
If i=1 Then s="alpha"
If i=2 Then s="beta"
If i=3 Then s="gamma"
If i=4 Then s="delta"
Select s
Case "alpha"
Print 1
Case "beta"
Print 2
Case "gamma"
Print 3
Case "delta"
Print 4
Default
Print 0
End Select
Next
