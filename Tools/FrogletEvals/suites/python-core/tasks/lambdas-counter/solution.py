def makeCounter(start):
    state = {"next": start}

    def counter():
        current = state["next"]
        state["next"] += 1
        return current

    return counter
