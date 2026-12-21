Global log$=""
Gosub sub1
Print log
End
.sub1
log=log+"1("
Gosub sub2
log=log+")"
Return
.sub2
log=log+"2"
Return
