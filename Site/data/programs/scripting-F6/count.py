from threading import Thread

count = 0

def bump(n):
    global count
    for i in range(n):
        count += 1

threads = [Thread(target=bump, args=(200_000,)) for t in range(4)]
for t in threads:
    t.start()
for t in threads:
    t.join()
print(count, "of 800000")
