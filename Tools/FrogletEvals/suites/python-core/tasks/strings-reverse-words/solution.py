def reverseWords(text):
    if text == "":
        return ""
    return " ".join(reversed(text.split(" ")))
