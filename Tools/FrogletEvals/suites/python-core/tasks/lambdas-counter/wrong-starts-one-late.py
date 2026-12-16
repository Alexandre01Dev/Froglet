def makeCounter(start):
    state = {"next": start}

    def counter():
        state["next"] += 1
        return state["next"]

    return counter
