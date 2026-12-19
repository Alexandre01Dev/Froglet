; froglet-obligation 1
; id: error.ensures.1
; show: x: Int
; fake: error
(declare-const |x| Int)
(assert (not (> |x| 0)))
(check-sat)
(get-model)
