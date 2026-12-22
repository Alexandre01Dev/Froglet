//! Every kind of value of club.flet, from Rust: what goes and comes, what is refused, what is let go of.
use club::{Bell, Ending, Entry, Error, Folder, Game, Level, Member, Named, Spot, Table, Timed};
use std::collections::HashMap;
use std::sync::{Arc, Mutex};

fn refused<T: std::fmt::Debug>(what: &str, answer: Result<T, Error>) {
    match answer {
        Ok(value) => println!("{what}: {value:?}, which should have been refused"),
        Err(wrong) => println!("{what}: {wrong}"),
    }
}

fn main() -> Result<(), Error> {
    println!("{} {} {}", club::area_float(3.0)?, club::area_float_float(2.0, 5.0)?, club::widths(-1, 2, 3, 4, 0.5, true)?);
    println!("{} | {}", club::greeting("Zoé 🐸", 2, true, Some("ça va"))?, club::greeting("you", 1, false, None)?);
    println!("{:?}", club::turned(Table { from: Spot { row: 1, seat: 2 }, open: false, size: 1.5 })?);
    println!("{:?} {:?} {:?} {:?}", club::next(None)?, club::next(Some(Level::Master))?, club::half(Some(9))?, club::half(None)?);

    let kim = Member {
        name: "Kim".into(),
        level: Level::Club,
        rating: None,
        seat: Some(Spot { row: 3, seat: 4 }),
        friends: vec!["Zoé".into(), "Lou".into()],
        points: HashMap::from([("a".into(), 1), ("b".into(), 2)]),
    };
    let promoted = club::promote(&kim)?;
    println!("{} {:?} {:?} {:?} {:?} {}", promoted.name, promoted.level, promoted.rating, promoted.seat, promoted.friends, promoted.points["a"]);
    println!("{:?} {} {}", club::ratings(&[kim.clone(), promoted.clone()])?["KIM"], club::levels(&[kim.clone(), promoted])?.len(),
        club::by_level(&HashMap::from([(Level::Club, vec!["a".into(), "b".into()]), (Level::Master, vec![])]))?);
    println!("{:?}", club::endings()?);
    for ending in club::endings()? {
        if let Ending::Score(points, share) = ending {
            println!("score {points} {share}");
        }
    }
    println!("{}", club::told(&Ending::Match(vec![Ending::Draw, Ending::After(Box::new(Ending::Win("x".into())), None)]))?);
    println!("{:?}", club::deepest(&Folder { name: "a".into(), inside: vec![], next: None })?);

    let games = club::games(2)?;
    println!("{} {:?} {}", games[0].as_timed().is_none(), games[1].as_timed().map(|timed| timed.seconds()), games[1].label()?);
    println!("{:?}", club::labels(&[Entry { game: games[1].clone(), note: None }, Entry { game: Game::blitz(5)?, note: Some("fast".into()) }])?);
    println!("{} {}", club::busiest(None, None)?.is_none(), club::busiest(Some(&games[0]), None)?.unwrap().title());
    games[0].play(1)?;
    games[0].set_moves(games[0].moves() + 3);
    println!("{} {} {}", club::busiest(Some(&games[0]), Some(&games[1]))?.unwrap().moves(), Game::limit()?, Game::made());
    let clock = Timed::new("clock", 2.5)?;
    let named: &Named = &clock;
    println!("{} {} {} {}", clock.title(), clock.play(2)?, club::label_of(&clock)?, named.as_timed().is_some());

    println!("{}", club::each(&["a".into(), "Zoé 🐸".into()], |name, place| { println!("{name} {place}"); Ok(place + 1) })?);
    println!("{:?}", club::chosen(&games, |game| Ok(game.as_timed().is_some()))?.iter().map(|game| game.title()).collect::<Vec<_>>());
    println!("{:?}", club::changed(&kim, |member| Ok(Member { rating: Some(member.rating.unwrap_or(0) + 1), ..member }))?.rating);
    println!("{} {}", club::played(|| Ok(Some(Game::new("new", 4)?)))?, club::played(|| Ok(None))?);
    println!("{} | {} | {}", club::attempt(|| Ok(()))?, club::attempt(|| Err(Error::new("MINE", "no")))?, club::attempt(|| club::parse("").map(|_| ()))?);
    let rung = Arc::new(Mutex::new(vec![]));
    let kept = rung.clone();
    let bell = Bell::new(move |number| { kept.lock().unwrap().push(number); Ok(()) })?;
    bell.press()?;
    std::thread::scope(|threads| { threads.spawn(|| bell.press().unwrap()); });
    println!("{:?} {}", rung.lock().unwrap(), Arc::strong_count(&rung));
    drop(bell);
    club::half(None)?;
    println!("gone with the bell: {}", Arc::strong_count(&rung) == 1);
    println!("{}", club::each(&vec!["x".to_string(); 100000], |_, _| Ok(1))?);

    println!("{:?} {:?} {} {}", club::reversed(&[1, 2, 0])?, club::reversed(&[])?, club::lambda(1, 2)?, club::parse("four")?);

    refused("no number", club::parse(""));
    refused("a UInt64 above the greatest Int", club::widths(0, 0, 0, u64::MAX, 0.0, false));
    refused("a move back", clock.play(-1));
    refused("a function that fails", club::each(&["a".into()], |name, _| Err(Error::new("MINE", name))));
    std::panic::set_hook(Box::new(|_| {}));
    refused("a function that panics", club::each(&["a".into()], |name, _| panic!("{name} is wrong")));
    let _ = std::panic::take_hook();
    println!("its code: {}", club::parse("").unwrap_err().code());
    let many = "🐸".repeat(100000);
    println!("{} {}", club::greeting(&many, 1, false, None)? == format!("hello {many}"), club::reversed(&vec![0; 1000000])?.len());

    let threads: Vec<_> = (0..6)
        .map(|number| {
            std::thread::spawn(move || {
                let mut wrong = 0;
                for turn in 0..3000 {
                    let game = Game::new(&format!("g{number}"), turn).unwrap();
                    let copy = game.clone();
                    if game.play(1) != Ok(turn + 1) || copy.title() != format!("g{number}") {
                        wrong += 1;
                    }
                    // A function that calls the library, while the others wait for it.
                    let halves = club::each(&["a".into(), "b".into()], move |_, place| Ok(club::half(Some(turn))?.unwrap() + place));
                    if halves != Ok(turn / 2 * 2 + 1) {
                        wrong += 1;
                    }
                    if game.play(-1).unwrap_err().code() != "NO_WAY_BACK" {
                        wrong += 1;
                    }
                }
                wrong
            })
        })
        .collect();
    println!("6 threads: {} wrong answers", threads.into_iter().map(|thread| thread.join().unwrap()).sum::<i32>());
    Ok(())
}
