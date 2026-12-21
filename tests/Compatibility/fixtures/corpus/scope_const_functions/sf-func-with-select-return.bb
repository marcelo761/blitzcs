Function Classify$(n%)
Select n
Case 0
Return "z"
Case 1,2
Return "s"
Default
Return "b"
End Select
End Function
Print Classify(0)+Classify(2)+Classify(9)
