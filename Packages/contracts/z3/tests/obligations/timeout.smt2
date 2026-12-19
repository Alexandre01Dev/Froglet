; froglet-obligation 1
; id: timeout.ensures.1
; show: x: Int
; fake: timeout
(declare-const |x| Int)
(assert (not (> |x| 0)))
(check-sat)
(get-model)
