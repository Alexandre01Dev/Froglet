from .. import models


def shout(user: models.User) -> str:
    return user.name.upper()
