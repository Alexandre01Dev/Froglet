#!/bin/sh
# Stands in for z3 by printing, byte for byte, an answer recorded from the real Z3 (the file named by REPLAY_Z3_ANSWER).
# It reads no argument and no input: the package calls it as it calls z3 (`-smt2 -T:<s> <script>`).
cat "$REPLAY_Z3_ANSWER"
