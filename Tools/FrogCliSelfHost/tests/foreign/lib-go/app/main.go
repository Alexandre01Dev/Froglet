// Every kind of value of club.flet, from Go: what goes and comes, what is refused, what is let go of.
package main

import (
	"errors"
	"fmt"
	"io"
	"os"
	"runtime"
	"sort"
	"strings"
	"sync"
	"sync/atomic"

	"example.com/club"
)

// must is the value of a call that cannot fail here.
func must[T any](value T, err error) T {
	if err != nil {
		panic(err)
	}
	return value
}

func refused[T any](what string, value T, err error) {
	if err == nil {
		fmt.Printf("%s: %v, which should have been refused\n", what, value)
		return
	}
	fmt.Printf("%s: %v\n", what, err)
}

func panics(what string, call func()) {
	defer func() { fmt.Printf("%s: panic: %v\n", what, recover()) }()
	call()
	fmt.Println(what, "should have been refused")
}

func shown[T any](value *T) string {
	if value == nil {
		return "nil"
	}
	return fmt.Sprint(*value)
}

func values() {
	fmt.Println(must(club.AreaFloat(3)), must(club.AreaFloatFloat(2, 5)), must(club.Widths(-1, 2, 3, 4, 0.5, true)))
	fmt.Println(must(club.Greeting("Zoé 🐸", 2, true, club.Ptr("ça va"))), "|", must(club.Greeting("you", 1, false, nil)))
	fmt.Printf("%+v\n", must(club.Turned(club.Table{From: club.Spot{Row: 1, Seat: 2}, Size: 1.5})))
	fmt.Println(shown(must(club.Next(nil))), shown(must(club.Next(club.Ptr(club.LevelMaster)))), shown(must(club.Half(club.Ptr(int64(9))))), shown(must(club.Half(nil))))

	kim := club.Member{Name: "Kim", Level: club.LevelClub, Seat: &club.Spot{Row: 3, Seat: 4}, Friends: []string{"Zoé", "Lou"}, Points: map[string]int64{"a": 1, "b": 2}}
	promoted := must(club.Promote(kim))
	fmt.Println(promoted.Name, promoted.Level, *promoted.Rating, promoted.Seat, promoted.Friends, promoted.Points)
	ratings := must(club.Ratings([]club.Member{kim, promoted}))
	fmt.Println(len(ratings), shown(ratings["KIM"]), ratings["Kim"] == nil, must(club.Levels([]club.Member{kim, promoted})))
	fmt.Println(must(club.ByLevel(map[club.Level][]string{club.LevelClub: {"a", "b"}, club.LevelMaster: nil})))
	for _, ending := range must(club.Endings()) {
		switch ending := ending.(type) {
		case club.EndingScore:
			fmt.Printf("score %d %g; ", ending.Value1, ending.Value2)
		case club.EndingWin:
			fmt.Printf("%s won; ", ending.Value)
		default:
			fmt.Printf("%s; ", must(club.Told(ending)))
		}
	}
	fmt.Println()
	fmt.Println(must(club.Told(club.EndingMatch{[]club.Ending{club.EndingDraw{}, club.EndingAfter{club.EndingWin{"x"}, nil}}})))
	deepest := must(club.Deepest(club.Folder{Name: "a"}))
	fmt.Println(deepest.Name, len(deepest.Inside), deepest.Next.Name, deepest.Next.Next == nil, deepest.Inside[1].Inside != nil)
	fmt.Println(must(club.Reversed([]byte{1, 2, 0})), len(must(club.Reversed(nil))), must(club.Lambda(1, 2)), must(club.Parse("four")))
}

func objects() {
	games := must(club.Games(2))
	_, first := games[0].AsTimed()
	timed, second := games[1].AsTimed()
	fmt.Println(first, second, timed.Seconds(), must(games[1].Label()))
	fmt.Println(must(club.Labels([]club.Entry{{Game: games[1]}, {must(club.NewGameBlitz(5)), club.Ptr("fast")}})))
	fmt.Println(must(club.Busiest(nil, nil)) == nil, must(club.Busiest(games[0], nil)).Title())
	must(games[0].Play(1))
	games[0].SetMoves(games[0].Moves() + 3)
	fmt.Println(must(club.Busiest(games[0], games[1])).Moves(), must(club.GameLimit()), club.GameMade())

	clock := must(club.NewTimed("clock", 2.5))
	var named club.Named = clock
	fmt.Println(clock.Title(), must(clock.Play(2)), must(club.LabelOf(clock)), must(named.Label()))
	fmt.Println(must(club.Busiest(&clock.Game, games[1])).Title())

	refused("a move back", 0, second2(clock.Play(-1)))
	var closer io.Closer = clock
	fmt.Println(closer.Close(), clock.Close())
	refused("a game let go", 0, second2(clock.Play(1)))
	refused("a game let go, in a list", 0, second2(club.Labels([]club.Entry{{Game: &clock.Game}})))
	refused("a game let go, as a parameter", 0, second2(club.LabelOf(clock)))
	panics("its title", func() { clock.Title() })
	panics("its seconds changed", func() { clock.SetSeconds(1) })
}

func second2[T any](_ T, err error) error { return err }

func functions() {
	fmt.Println(must(club.Each([]string{"a", "Zoé 🐸"}, func(name string, place int64) (int64, error) {
		fmt.Println(name, place)
		return place + 1, nil
	})))
	games := must(club.Games(4))
	for _, game := range must(club.Chosen(games, func(game *club.Game) (bool, error) { _, ok := game.AsTimed(); return ok, nil })) {
		fmt.Print(game.Title(), " ")
	}
	changed := must(club.Changed(club.Member{Name: "Lou"}, func(member club.Member) (club.Member, error) {
		if member.Rating == nil {
			member.Rating = club.Ptr(int64(0))
		}
		*member.Rating++
		return member, nil
	}))
	fmt.Println(*changed.Rating)
	fmt.Println(must(club.Played(func() (*club.Game, error) { return club.NewGame("new", 4) })), must(club.Played(func() (*club.Game, error) { return nil, nil })))
	fmt.Println(must(club.Attempt(func() error { return nil })), "|", must(club.Attempt(func() error { return io.EOF })), "|",
		must(club.Attempt(func() error { return second2(club.Parse("")) })), "|", must(club.Attempt(func() error { panic("no way") })))

	// What a function fails with comes out as itself.
	_, err := club.Each([]string{"a"}, func(name string, _ int64) (int64, error) { return 0, fmt.Errorf("%s: %w", name, io.ErrUnexpectedEOF) })
	fmt.Println(err, errors.Is(err, io.ErrUnexpectedEOF))
	_, err = club.Each([]string{"a"}, func(string, int64) (int64, error) {
		return 0, &club.Error{Code: "MINE", Message: "with\x00zero and \xff"}
	})
	fmt.Printf("%q %v\n", err, errors.Is(err, &club.Error{Code: "MINE"}))
	panics("a function that panics", func() {
		club.Each([]string{"a"}, func(name string, _ int64) (int64, error) { panic(name + " is wrong") })
	})
	refused("then a call as usual", 0, second2(club.Parse("")))
	refused("a nil function", 0, second2(club.Each(nil, nil)))

	// A listener that the library keeps, called on whatever goroutine presses.
	rung := []int64{}
	bell := must(club.NewBell(func(number int64) error { rung = append(rung, number); return nil }))
	must(bell.Press())
	done := make(chan bool)
	go func() { must(bell.Press()); done <- true }()
	<-done
	bell.Silence()
	must(bell.Press())
	fmt.Println(rung)
	count := int64(0)
	fmt.Println(must(club.Each(make([]string, 100000), func(string, int64) (int64, error) { count++; return 1, nil })), count)
	// Fifty calls one inside the other, on one goroutine.
	var nested func(depth int64) (int64, error)
	nested = func(depth int64) (int64, error) {
		if depth == 0 {
			return club.Parse("four")
		}
		return club.Each([]string{"x"}, func(string, int64) (int64, error) { return nested(depth - 1) })
	}
	fmt.Println(must(nested(50)))
}

func refusals() {
	refused("no number", 0, second2(club.Parse("")))
	refused("a UInt64 above the greatest Int", 0, second2(club.Widths(0, 0, 0, 1<<63, 0, false)))
	refused("half a letter", "", second2(club.Greeting("\xf0\x9f", 1, false, nil)))
	refused("a level of 3", 0, second2(club.Next(club.Ptr(club.Level(3)))))
	refused("a level of 3 in a member", 0, second2(club.Promote(club.Member{Level: 3})))
	refused("a nil game", 0, second2(club.LabelOf(nil)))
	refused("a nil game of a type", 0, second2(club.LabelOf((*club.Timed)(nil))))
	refused("a nil game in a list", 0, second2(club.Labels([]club.Entry{{}})))
	refused("a nil ending", 0, second2(club.Told(nil)))
	refused("a nil in a list", 0, second2(club.Told(club.EndingMatch{[]club.Ending{nil}})))
	var wrong *club.Error
	_, err := club.Parse("")
	fmt.Println("its code:", errors.As(err, &wrong) && wrong.Code == "EMPTY", errors.Is(err, &club.Error{Code: "EMPTY"}), errors.Is(err, &club.Error{Code: "FULL"}))
	many := strings.Repeat("🐸", 100000)
	fmt.Println(must(club.Greeting(many, 1, false, nil)) == "hello "+many, len(must(club.Reversed(make([]byte, 1000000)))), club.Level(7))
	fmt.Println(must(club.Greeting("a\x00b", 1, false, nil)) == "hello a\x00b", must(club.Half(club.Ptr(int64(-9223372036854775808)))) != nil)
}

// threads: goroutines that move from thread to thread, each with errors of its own.
func threads() {
	var wrong int32
	var all sync.WaitGroup
	for number := 0; number < 64; number++ {
		number := number
		all.Add(1)
		go func() {
			defer all.Done()
			for turn := int64(0); turn < 500; turn++ {
				title := fmt.Sprint("g", number)
				game := must(club.NewGame(title, turn))
				if must(game.Play(1)) != turn+1 || game.Title() != title {
					atomic.AddInt32(&wrong, 1)
				}
				// A function that calls the library, while the others wait for it.
				halves := must(club.Each([]string{"a", "b"}, func(_ string, place int64) (int64, error) {
					half, err := club.Half(&turn)
					if turn%50 == 0 {
						runtime.Gosched()
					}
					return *half + place, err
				}))
				if halves != turn/2*2+1 {
					atomic.AddInt32(&wrong, 1)
				}
				mine := fmt.Sprint(number, " ", turn)
				_, err := club.Each([]string{"a"}, func(string, int64) (int64, error) { return 0, errors.New(mine) })
				if err.Error() != mine {
					atomic.AddInt32(&wrong, 1)
				}
				if _, err := game.Play(-1); !errors.Is(err, &club.Error{Code: "NO_WAY_BACK"}) {
					atomic.AddInt32(&wrong, 1)
				}
				if turn%2 == 0 {
					game.Close()
				}
			}
		}()
	}
	all.Wait()
	fmt.Println("64 goroutines:", wrong, "wrong answers")
}

// collect runs the finalizers, and the call after which the library has let go of what they did.
func collect() int64 {
	for k := 0; k < 4; k++ {
		runtime.GC()
		// The one goroutine of finalizers has done those before this one.
		done := make(chan bool)
		runtime.SetFinalizer(new(*int), func(**int) { close(done) })
		runtime.GC()
		<-done
	}
	must(club.Half(nil))
	return liveBlocks()
}

func memory() {
	before := collect()
	for k := 0; k < 100000; k++ {
		must(club.NewGame("dropped", 0))
	}
	fmt.Println("100000 games dropped, left:", collect()-before)
	for k := 0; k < 100000; k++ {
		must(club.Each([]string{"a"}, func(string, int64) (int64, error) { return 1, nil }))
	}
	for k := 0; k < 1000; k++ {
		bell := must(club.NewBell(func(int64) error { return nil }))
		must(bell.Press())
		must(club.Games(20))
		club.Told(nil)
	}
	fmt.Println("functions and lists of games dropped, left:", collect()-before)
}

func main() {
	values()
	objects()
	functions()
	refusals()
	threads()
	awkward()
	memory()
	names := []string{}
	for name := range must(club.Levels([]club.Member{{Level: 0}, {Level: 2}})) {
		names = append(names, name.String())
	}
	sort.Strings(names)
	fmt.Fprintln(os.Stdout, names)
}
