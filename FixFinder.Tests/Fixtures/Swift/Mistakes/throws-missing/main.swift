enum E: Error { case bad }
func check(_ n: Int) { if n > 1 { throw E.bad } }
check(1)
