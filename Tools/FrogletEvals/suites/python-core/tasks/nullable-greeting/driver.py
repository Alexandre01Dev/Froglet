print(greet("Ada"))
print(greet(None))
print(greet(""))
book = {"ada": "555-0100"}
print(phoneOf(book, "ada"), phoneOf(book, "bob"))
print(greet(phoneOf(book, "bob")), greet(phoneOf(book, "ada")))
