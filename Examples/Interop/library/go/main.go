// frog build --lib --for go scoring.flet && cd go && go run .
package main

import (
	"errors"
	"fmt"
	"log"

	"example.com/scoring"
)

func main() {
	kim, err := scoring.NewCard("Kim")
	if err != nil {
		log.Fatal(err)
	}
	defer kim.Close()
	lou, err := scoring.NewCard("Lou")
	if err != nil {
		log.Fatal(err)
	}
	defer lou.Close()

	points, _ := kim.Add(scoring.Jump{Distance: 120, Height: 30, Clean: true})
	medal, _ := kim.Medal()
	fmt.Println(points, "points for", kim.Player(), *medal)
	lou.Add(scoring.Jump{Distance: 80, Height: 5})
	podium, _ := scoring.Podium([]*scoring.Card{lou, kim})
	fmt.Println("the best first:", podium)

	_, err = lou.Add(scoring.Jump{Distance: -5})
	var foul *scoring.Error
	if errors.As(err, &foul) {
		fmt.Println(foul.Code+":", foul.Message)
	}
}
