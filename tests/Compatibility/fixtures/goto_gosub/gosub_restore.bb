Data 1, 2
.entry
Data 3
Restore entry
Local v%
Read v
Print v
For i%=1 To 2
    Gosub addStep
Next
End
.addStep
Print i*10
Return
