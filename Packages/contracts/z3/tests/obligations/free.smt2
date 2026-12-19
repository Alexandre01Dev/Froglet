; id: free.ensures.1
; show: x: Int
; show: y: Int
; show: half: Float
; fake: sat
; fake-model: (define-fun x () Int 7)
; fake-model: (define-fun half () Real (/ 1.0 2.0))
(declare-const |x| Int)
(declare-const |y| Int)
(declare-const |half| Real)
(assert (not (< |x| 5)))
(check-sat)
(get-model)
