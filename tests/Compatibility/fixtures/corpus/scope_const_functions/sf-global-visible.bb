Global g%=10
Function ReadG%()
Return g
End Function
Function SetG(v%)
g=v
End Function
SetG(42)
Print ReadG()
