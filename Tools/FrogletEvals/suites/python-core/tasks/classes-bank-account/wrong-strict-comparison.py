class Account:
    def __init__(self, owner):
        self._owner = owner
        self._balance = 0

    def deposit(self, amount):
        self._balance += amount

    def withdraw(self, amount):
        if amount >= self._balance:
            return False
        self._balance -= amount
        return True

    def balance(self):
        return self._balance

    def statement(self):
        return f"{self._owner}: {self._balance}"
