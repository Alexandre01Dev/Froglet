; froglet-obligation 1
; id: square.ensures.1
; clause: ensures result >= 0
; fake: unsat
; show: x: Int
; show: result: Int
(set-option :produce-models true)
(declare-const |x| Int)
(assert (and (<= (- 9223372036854775808) |x|) (<= |x| 9223372036854775807)))
(declare-const |result| Int)
(assert (and (<= (- 9223372036854775808) |result|) (<= |result| 9223372036854775807)))
; fact result == x * x
(assert (= |result| (* |x| |x|)))
; goal result >= 0
(assert (not (>= |result| 0)))
(check-sat)
(get-model)
