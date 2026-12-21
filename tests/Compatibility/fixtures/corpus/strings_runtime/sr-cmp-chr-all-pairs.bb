Local ok%=1
For i=0 To 254
If Not (Chr(i)<Chr(i+1)) Then ok=0
Next
Print ok
