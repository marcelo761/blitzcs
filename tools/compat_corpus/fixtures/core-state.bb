state=WriteFile("state.txt")
WriteLine state,"arguments="+CommandLine()
source=CreateBank(4)
PokeInt source,0,$12345678
ResizeBank source,8
WriteLine state,"size="+BankSize(source)
WriteLine state,"tail="+PeekInt(source,4)
result=CreateBank(8)
CopyBank source,0,result,2,4
WriteLine state,"copy="+Hex(PeekInt(result,2))
dataFile=WriteFile("bank.dat")
WriteLine state,"written="+WriteBytes(result,dataFile,2,4)
CloseFile dataFile
dataFile=ReadFile("bank.dat")
WriteLine state,"read="+ReadBytes(result,dataFile,0,8)
CloseFile dataFile
WriteLine state,"file-type="+FileType("bank.dat")
WriteLine state,"file-size="+FileSize("bank.dat")
WriteLine state,"readback="+Hex(PeekInt(result,0))
FreeBank result
FreeBank source
SeedRnd 1
ignore#=Rnd(1.0)
WriteLine state,"seed="+RndSeed()
WriteLine state,"last="+Right("alpha",3)
CloseFile state
End
