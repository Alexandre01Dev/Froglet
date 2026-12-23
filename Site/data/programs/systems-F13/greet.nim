type Person = ref object
  name: string

proc greet(p: Person): string = "Hello " & p.name

var who: Person = nil
echo greet(who)
