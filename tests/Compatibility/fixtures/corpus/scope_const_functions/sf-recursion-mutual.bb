Function IsEven%(n%)
If n=0 Then Return 1
Return IsOdd(n-1)
End Function
Function IsOdd%(n%)
If n=0 Then Return 0
Return IsEven(n-1)
End Function
Print IsEven(10)
Print IsOdd(10)
Print IsOdd(7)
