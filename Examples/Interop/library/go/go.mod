module contest

go 1.18

require example.com/scoring v0.0.0

// Where frog made it. Published under a name of its own, it is a line of `require` like any other.
replace example.com/scoring => ../build/go/scoring
