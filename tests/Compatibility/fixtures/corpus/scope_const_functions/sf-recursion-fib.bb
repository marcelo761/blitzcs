Function Fib%(n%)
If n<=1 Then Return n
Return Fib(n-1)+Fib(n-2)
End Function
Print Fib(0)
Print Fib(1)
Print Fib(10)
