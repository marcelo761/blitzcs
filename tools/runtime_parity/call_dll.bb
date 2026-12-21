dll$ = ".\call_dll.dll"
file = WriteFile("call_dll.out")
inputBank = CreateBank(8)
outputBank = CreateBank(12)

For iteration = 1 To 128
    PokeInt inputBank, 0, 31
    result = CallDLL(dll$, "BankProbe", inputBank, inputBank)
    WriteLine file, "shared " + result + " " + PeekInt(inputBank, 0) + " " + PeekInt(inputBank, 4)

    PokeInt inputBank, 0, 17
    result = CallDLL(dll$, "BankProbe", inputBank, outputBank)
    WriteLine file, "distinct " + result + " " + PeekInt(inputBank, 0) + " " + PeekInt(outputBank, 0) + " " + PeekInt(outputBank, 8)

    result = CallDLL(dll$, "BankProbe", 0, outputBank)
    WriteLine file, "output " + result + " " + PeekInt(outputBank, 0) + " " + PeekInt(outputBank, 8)

    result = CallDLL(dll$, "BankProbe", inputBank, 0)
    WriteLine file, "input " + result + " " + PeekInt(inputBank, 0)

    result = CallDLL(dll$, "BankProbe", 0, 0)
    WriteLine file, "neither " + result
Next

FreeBank inputBank
FreeBank outputBank
CloseFile file
End
