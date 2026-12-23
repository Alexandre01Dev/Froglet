import sys
import jump_count

print(jump_count.run("a b", "é", capture_output=True, text=True, encoding="utf-8").stdout.strip())
print(jump_count.run("--fail", capture_output=True).returncode, jump_count.__version__)
