Type N
Field v%
End Type
Local a.N=New N
Local h%=Handle(a)
Delete a
Print Object.N(h)=Null
Print Handle(a)=0
Print Handle(Null)=0
Print Object.N(0)=Null
