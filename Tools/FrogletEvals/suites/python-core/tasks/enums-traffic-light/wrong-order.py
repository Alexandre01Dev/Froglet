from enum import Enum


class Light(Enum):
    Red = 1
    Yellow = 2
    Green = 3


def next(light):
    return {Light.Red: Light.Yellow, Light.Yellow: Light.Green, Light.Green: Light.Red}[light]


def waitSeconds(light):
    return {Light.Red: 30, Light.Yellow: 5, Light.Green: 25}[light]
