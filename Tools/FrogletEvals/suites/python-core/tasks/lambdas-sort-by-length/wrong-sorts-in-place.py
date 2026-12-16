def byLength(words):
    words.sort(key=len)
    return words


def totalLength(words):
    return sum(len(word) for word in words)


def longWords(words, minimum):
    return [word for word in words if len(word) >= minimum]
