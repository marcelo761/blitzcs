Global n%=0
Function K%(v%)
n=n+1
Return v
End Function
Select 2
Case K(1)
Print 1
Case K(2)
Print 2
Case K(3)
Print 3
End Select
Print n
