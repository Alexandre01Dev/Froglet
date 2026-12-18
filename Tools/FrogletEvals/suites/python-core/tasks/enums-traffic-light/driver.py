print(next(Light.Red).name, next(Light.Green).name, next(Light.Yellow).name)
print(waitSeconds(Light.Red), waitSeconds(Light.Yellow), waitSeconds(Light.Green))
light = Light.Red
seconds = 0
for step in range(7):
    seconds += waitSeconds(light)
    light = next(light)
print(seconds, light.name)
