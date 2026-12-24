module app

go 1.18

require (
	example.com/club v0.0.0
	example.com/words v0.0.0
)

replace (
	example.com/club => ../out/go/club
	example.com/words => ../out/go/words
)
