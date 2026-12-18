def greet(name):
    if name is None:
        return "Hello, stranger!"
    return f"Hello, {name}!"


def phoneOf(book, name):
    return book.get(name)
