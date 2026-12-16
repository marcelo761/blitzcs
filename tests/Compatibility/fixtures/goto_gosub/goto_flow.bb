Goto skip
Print "bad"
.skip
Print "good"
Local i%=0
.again
i=i+1
If i<3 Then Goto again
Print i
Print CheckFn(5)
Function CheckFn%(n%)
    If n>0 Then Goto ok
    Return 0
.ok
    Return n*2
End Function
