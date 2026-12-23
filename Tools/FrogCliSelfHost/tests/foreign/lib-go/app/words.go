package main

import (
	"fmt"

	"example.com/words"
)

// awkward uses words.flet, a second library in the same program.
func awkward() {
	fmt.Println(must(words.Score_(words.Score{Points: 1, UserID: "abc", UserID_: 9})))
	failure := must(words.Error_(words.Error{Code: 40, Message: words.Ptr_("text")}, 2))
	fmt.Println(failure.Code, *failure.Message, must(words.Ptr("n", 5)), must(words.Empty_(words.Empty{}, nil)))
	fmt.Println(must(words.TypeProtocol_(words.TypeType, 1, 2, "len", true, 4, 2, 3)), words.TypeSelf_)

	grid := must(words.Grid_(words.Grid{
		Corners: map[words.Cell]string{{Row: 1, Column: -300}: "a", {Row: 2}: "b"},
		Marks:   map[words.Cell]bool{{Row: 5}: true, {Row: 6}: false},
		By:      map[bool][]*words.Cell{true: {nil, {Row: 7}}},
	}))
	fmt.Println(grid.Corners[words.Cell{Row: 2, Column: -300}], grid.Corners[words.Cell{Row: 3}], grid.Marks, grid.Seen == nil, len(grid.By), grid.By[true][0] == nil, *grid.By[true][1])
	seen := must(words.Grid_(words.Grid{Seen: map[words.Empty]bool{{}: true}}))
	fmt.Println(seen.Seen, len(seen.Corners), seen.Corners != nil)

	// Always the same, whatever order Go gives.
	first := must(words.Order(map[string]int64{"c": 1, "a": 2, "b": 3, "é": 4, "d": 5}, map[int64]bool{10: true, -2: true, 3: true, 4: false}))
	same := true
	for k := 0; k < 100; k++ {
		same = same && first == must(words.Order(map[string]int64{"c": 1, "a": 2, "b": 3, "é": 4, "d": 5}, map[int64]bool{10: true, -2: true, 3: true, 4: false}))
	}
	rows := func() string {
		return must(words.Rows(map[words.Cell]bool{{Row: 3}: true, {Row: 1}: true, {Row: 2, Column: 5}: true, {Row: 2}: true}, map[words.Cell]string{{Row: 9}: "z", {Row: 4}: "x", {Row: 7}: "y"}))
	}
	for k := 0; k < 100; k++ {
		same = same && rows() == rows()
	}
	fmt.Println(first, rows(), same)
	for _, text := range []words.String{{String: "x", Int: 1}, {Bytes: []byte{}, Lines: []string{}}, {Bytes: []byte("ab"), Lines: []string{"", "l"}}} {
		text = must(words.Strings(text))
		fmt.Printf("%q %d %v %v %q; ", text.String, text.Int, text.Bytes, text.Lines == nil, text.Lines)
	}
	fmt.Println()
	fmt.Println(must(words.Result_(words.ResultErr{words.Error{Code: 1}})).(words.ResultOptional).Value.(words.ResultErr).Value.Code, must(words.Result_(words.ResultOk{})) == words.Result(words.ResultOptional{words.ResultOk{}}))

	closers := must(words.Closers())
	for _, closer := range closers {
		switch closer := closer.(type) {
		case *words.Socket:
			fmt.Print("a socket ", closer.URL(), " ", closer.File_(), "; ")
		case *words.File:
			fmt.Print(closer, "; ")
		default:
			fmt.Print("what the library keeps to itself ", must(closer.Code()), "; ")
		}
	}
	fmt.Println(words.FileOpenFiles())
	fmt.Println(must(words.CloseAll(closers, func(closer words.Closer) (words.Closer, error) {
		if file, ok := closer.(*words.File); ok {
			return nil, file.Close()
		}
		return closer, nil
	})), words.FileOpenFiles())

	// The library's own Close, and what lets go of the object.
	file := closers[0].(*words.File)
	fmt.Println(file.Close(), "|", file, "|", must(file.String_()), must(file.ReadInt(1)), must(file.ReadIntInt(0, 0)) == "")
	fmt.Println(file.Release(), file)
	_, isSocket := closers[2].(*words.Socket).File.AsSocket()
	fmt.Println(isSocket, must(closers[2].(*words.Socket).FletHeld(1, 2, 3)))
	fmt.Println(must(words.Call(func(n int64) (int64, error) { return n * 2, nil }, func() (string, error) { return "given", nil })))
}
