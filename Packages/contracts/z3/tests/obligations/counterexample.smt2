; froglet-obligation 1
; id: clamp.ensures.1
; clause: ensures result >= 0
; show: p: Int
; show: strict: Bool
; fake: sat
; fake-model: (define-fun p () Int
; fake-model:   (- 3))
; fake-model: (define-fun strict () Bool
; fake-model:   true)
; fake-model: (define-fun froglet.div ((a Int) (b Int)) Int (div a b))
(declare-const |p| Int)
(declare-const |strict| Bool)
(assert (not (>= |p| 0)))
(check-sat)
(get-model)
