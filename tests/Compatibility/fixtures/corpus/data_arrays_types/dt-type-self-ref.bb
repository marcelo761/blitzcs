Type N
Field v%
Field nextItem.N
End Type
Local a.N=New N:a\v=1
Local b.N=New N:b\v=2
a\nextItem=b
Print a\nextItem\v
Print b\nextItem=Null
