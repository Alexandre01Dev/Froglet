; froglet-obligation 1
; id: garbage.ensures.1
; show: x: Int
; fake: garbage
(declare-const |x| Int)
(assert (not (> |x| 0)))
(check-sat)
(get-model)
