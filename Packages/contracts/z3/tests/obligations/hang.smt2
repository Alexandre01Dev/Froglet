; froglet-obligation 1
; id: hang.ensures.1
; show: x: Int
; fake: hang
(declare-const |x| Int)
(assert (not (> |x| 0)))
(check-sat)
(get-model)
