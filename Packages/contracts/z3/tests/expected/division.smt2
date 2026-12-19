; froglet-obligation 1
; id: half.ensures.1
; fake: unsat
; show: n: Int
; show: xs.length: Int
(set-option :produce-models true)
; Froglet's Int division truncates toward zero (-7 / 2 is -3); SMT-LIB's div rounds down.
(define-fun froglet.div ((a Int) (b Int)) Int
  (ite (>= a 0) (ite (> b 0) (div a b) (- (div a (- b))))
                (ite (> b 0) (- (div (- a) b)) (div (- a) (- b)))))
; Froglet's % keeps the sign of the left side (-7 % 2 is -1).
(define-fun froglet.rem ((a Int) (b Int)) Int (- a (* b (froglet.div a b))))
(declare-const |n| Int)
(assert (and (<= (- 9223372036854775808) |n|) (<= |n| 9223372036854775807)))
(declare-const |xs.length| Int)
(assert (and (<= 0 |xs.length|) (<= |xs.length| 9223372036854775807)))
; fact n >= -100 && n <= 100
(assert (and (>= |n| (- 100)) (<= |n| 100)))
; fact xs.length > 0
(assert (> |xs.length| 0))
; goal n / 2 * 2 + n % 2 == n implies abs(n % 2) < 2 && (if (n < 0) -n else n) >= 0
(assert (not (=> (= (+ (* (froglet.div |n| 2) 2) (froglet.rem |n| 2)) |n|) (and (< (abs (froglet.rem |n| 2)) 2) (>= (ite (< |n| 0) (- |n|) |n|) 0)))))
(check-sat)
(get-model)
