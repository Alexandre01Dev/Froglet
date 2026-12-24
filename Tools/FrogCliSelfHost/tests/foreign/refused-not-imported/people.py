class Owner:
    def __init__(self, name: str):
        self.name = name

    def greet(self) -> str:
        return "hi " + self.name
