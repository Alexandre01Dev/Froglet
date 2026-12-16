def padLeft(text, width, fill=" "):
    while len(text) < width:
        text = fill + text
    return text
