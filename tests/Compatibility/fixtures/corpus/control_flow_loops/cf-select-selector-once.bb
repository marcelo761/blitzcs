Global c%=0
Function Pick%()
c=c+1
Return 2
End Function
Select Pick()
Case 1
Print 1
Case 2
Print 2
End Select
Print c
