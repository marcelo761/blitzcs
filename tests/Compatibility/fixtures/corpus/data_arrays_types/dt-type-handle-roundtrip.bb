Type N
Field v%
End Type
Local a.N=New N:a\v=42
Local h%=Handle(a)
Local b.N=Object.N(h)
Print h<>0
Print a=b
Print b\v
