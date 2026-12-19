; froglet-obligation 1
; id: square.ensures.1
; clause: ensures result >= 0
; show: x: Int
; fake: unsat
(declare-const |x| Int)
(assert (not (>= (* |x| |x|) 0)))
(check-sat)
(get-model)
