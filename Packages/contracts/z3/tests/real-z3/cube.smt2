; froglet-obligation 1
; id: cube.ensures.1
; clause: ensures a * a * a + b * b * b != c * c * c
; at: cube.flet:1
; show: a: Int
; show: b: Int
; show: c: Int
(set-option :produce-models true)
(declare-const |a| Int)
(declare-const |b| Int)
(declare-const |c| Int)
(assert (and (> |a| 0) (> |b| 0) (> |c| 0)))
(assert (not (not (= (+ (* |a| |a| |a|) (* |b| |b| |b|)) (* |c| |c| |c|)))))
(check-sat)
(get-model)
