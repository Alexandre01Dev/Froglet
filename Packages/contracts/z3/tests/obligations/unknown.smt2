; froglet-obligation 1
; id: unknown.ensures.1
; show: x: Int
; fake: unknown
(declare-const |x| Int)
(assert (not (> |x| 0)))
(check-sat)
(get-model)
