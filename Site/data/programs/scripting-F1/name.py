def nick(id: int) -> str | None:
    if id == 1:
        return "Lily"
    return None

print("looking for number 2")
print(len(nick(2)))
