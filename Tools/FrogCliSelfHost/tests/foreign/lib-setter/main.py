from bell import Bell, Door

heard = []
bell = Bell()
bell.set_on_ring(lambda times: heard.append(times))
bell.ring(3)
print(heard, bell.count)
door = Door()
door.set_on_open(print)
door.open("Kim")
