; froglet-obligation 1
; id: crash.ensures.1
; show: x: Int
; fake: crash
(declare-const |x| Int)
(assert (not (> |x| 0)))
(check-sat)
(get-model)
