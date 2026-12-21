Type N
Field v%
End Type
Local a.N=New N:a\v=1
Local b.N=New N:b\v=2
Insert a Before a
Insert b After b
For x.N=Each N
Print x\v
Next
