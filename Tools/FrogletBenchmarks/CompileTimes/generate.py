#!/usr/bin/env python3
"""Writes one generated program in Froglet, Rust, C#, Go and C, for compile-time measurements.

The five programs are the same program: N modules of K functions each. Every function runs a short loop of integer
arithmetic with a branch, builds a two-field record, puts two values in a list (a fixed array in C) and calls the
previous function of its module; the first function of a module calls an exported leaf of the previous module, so
the modules form an import chain. main calls every module's last function and prints the sum, which is the same in
all five languages (checked by measure.py with --check).

    generate.py <out-dir> --modules N --functions K

writes <out-dir>/{froglet,rust,csharp,go,c}. The layout is each language's usual one: a Froglet project of one file
per module; one Cargo crate with one Rust module per file; one C# project with one static class per file; one Go
module with one package per module (Go compiles and caches per package); one .c and .h per module with a Makefile.

Differences that cannot be avoided, stated in the report: Froglet's Int arithmetic is checked for overflow, as is
Rust's in debug builds; C#, Go and C do not check by default. The values stay below 2^31, so no check ever fails.
C has no growable list in its standard library, so the C program uses a fixed array of two elements.
"""
import argparse
import os
import shutil

MOD = 1000003


def name(i):
    return f"m{i:04d}"


def body_values(i, j):
    # Constants that differ per function, so no two functions are textually identical.
    return j + 1, (i * 31 + j * 7) % 97 + 1


def froglet(out, n, k):
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, "froglet.fletproj"), "w", encoding="utf-8", newline="\n") as f:
        f.write("name        gen\nversion     0.1.0\nfroglet     0.1\ndescription Generated program for compile-time measurements\ninclude std\n")
    for i in range(n):
        lines = [f"// Generated module {i} of {n}.", ""]
        if i > 0:
            lines += [f"import {name(i - 1)}.{{leaf{i - 1}}};", ""]
        lines += [f"export record R{i} {{ a: Int, b: Int }}", ""]
        lines += [f"export fun leaf{i}(x: Int): Int {{", f"    return (x * 7 + {i}) % {MOD};", "}", ""]
        for j in range(k):
            add, c = body_values(i, j)
            prev = f"f{i}_{j - 1}(x)" if j > 0 else (f"leaf{i - 1}(x)" if i > 0 else "0")
            lines += [
                f"fun f{i}_{j}(x: Int): Int {{",
                f"    Int acc = x + {add};",
                "    Int k = 0;",
                "    while (k < 4) {",
                "        if (acc % 3 == 0) {",
                "            acc = acc * 5 + k;",
                "        } else {",
                f"            acc = acc * 3 + {c};",
                "        }",
                f"        acc = acc % {MOD};",
                "        k += 1;",
                "    }",
                f"    R{i} r = R{i}(a: acc, b: k);",
                "    List<Int> xs = [];",
                "    xs.add(r.a);",
                "    xs.add(r.b);",
                f"    return (xs[0] + xs[1] + {prev}) % {MOD};",
                "}",
                "",
            ]
        lines += [f"export fun run{i}(x: Int): Int {{", f"    return f{i}_{k - 1}(x);", "}"]
        with open(os.path.join(out, f"{name(i)}.flet"), "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(lines) + "\n")
    lines = ["// Generated entry point.", ""]
    lines += [f"import {name(i)}.{{run{i}}};" for i in range(n)]
    lines += ["", "fun main(): Int {", "    Int sum = 0;"]
    lines += [f"    sum = (sum + run{i}({i})) % {MOD};" for i in range(n)]
    lines += ["    return sum;", "}"]
    with open(os.path.join(out, "main.flet"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")


def rust(out, n, k):
    src = os.path.join(out, "src")
    os.makedirs(src, exist_ok=True)
    with open(os.path.join(out, "Cargo.toml"), "w", encoding="utf-8", newline="\n") as f:
        f.write('[package]\nname = "gen"\nversion = "0.1.0"\nedition = "2021"\n\n[dependencies]\n')
    for i in range(n):
        lines = [f"// Generated module {i} of {n}.", ""]
        if i > 0:
            lines += [f"use crate::{name(i - 1)}::leaf{i - 1};", ""]
        lines += [f"pub struct R{i} {{", "    pub a: i64,", "    pub b: i64,", "}", ""]
        lines += [f"pub fn leaf{i}(x: i64) -> i64 {{", f"    (x * 7 + {i}) % {MOD}", "}", ""]
        for j in range(k):
            add, c = body_values(i, j)
            prev = f"f{i}_{j - 1}(x)" if j > 0 else (f"leaf{i - 1}(x)" if i > 0 else "0")
            lines += [
                f"fn f{i}_{j}(x: i64) -> i64 {{",
                f"    let mut acc = x + {add};",
                "    let mut k = 0;",
                "    while k < 4 {",
                "        if acc % 3 == 0 {",
                "            acc = acc * 5 + k;",
                "        } else {",
                f"            acc = acc * 3 + {c};",
                "        }",
                f"        acc %= {MOD};",
                "        k += 1;",
                "    }",
                f"    let r = R{i} {{ a: acc, b: k }};",
                "    let mut xs: Vec<i64> = Vec::new();",
                "    xs.push(r.a);",
                "    xs.push(r.b);",
                f"    (xs[0] + xs[1] + {prev}) % {MOD}",
                "}",
                "",
            ]
        lines += [f"pub fn run{i}(x: i64) -> i64 {{", f"    f{i}_{k - 1}(x)", "}"]
        with open(os.path.join(src, f"{name(i)}.rs"), "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(lines) + "\n")
    # The last module's leaf is never called, in any of the five programs; Rust alone warns about it.
    lines = ["// Generated entry point.", "#![allow(dead_code)]", ""]
    lines += [f"mod {name(i)};" for i in range(n)]
    lines += ["", "fn main() {", "    let mut sum: i64 = 0;"]
    lines += [f"    sum = (sum + {name(i)}::run{i}({i})) % {MOD};" for i in range(n)]
    lines += ['    println!("{}", sum);', "}"]
    with open(os.path.join(src, "main.rs"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")


def csharp(out, n, k):
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, "Gen.csproj"), "w", encoding="utf-8", newline="\n") as f:
        f.write(
            '<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n'
            "    <TargetFramework>net10.0</TargetFramework>\n    <Nullable>enable</Nullable>\n"
            "    <ImplicitUsings>disable</ImplicitUsings>\n  </PropertyGroup>\n</Project>\n"
        )
    for i in range(n):
        cls = f"M{i:04d}"
        lines = [f"// Generated module {i} of {n}.", "using System.Collections.Generic;", "", "namespace Gen;", ""]
        lines += [f"public static class {cls}", "{", "    public sealed record R(long A, long B);", ""]
        lines += [f"    public static long Leaf(long x)", "    {", f"        return (x * 7 + {i}) % {MOD};", "    }", ""]
        for j in range(k):
            add, c = body_values(i, j)
            prev = f"F{j - 1}(x)" if j > 0 else (f"M{i - 1:04d}.Leaf(x)" if i > 0 else "0")
            lines += [
                f"    private static long F{j}(long x)",
                "    {",
                f"        long acc = x + {add};",
                "        long k = 0;",
                "        while (k < 4)",
                "        {",
                "            if (acc % 3 == 0)",
                "            {",
                "                acc = acc * 5 + k;",
                "            }",
                "            else",
                "            {",
                f"                acc = acc * 3 + {c};",
                "            }",
                f"            acc %= {MOD};",
                "            k += 1;",
                "        }",
                "        R r = new(acc, k);",
                "        List<long> xs = new();",
                "        xs.Add(r.A);",
                "        xs.Add(r.B);",
                f"        return (xs[0] + xs[1] + {prev}) % {MOD};",
                "    }",
                "",
            ]
        lines += ["    public static long Run(long x)", "    {", f"        return F{k - 1}(x);", "    }", "}"]
        with open(os.path.join(out, f"{cls}.cs"), "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(lines) + "\n")
    lines = ["// Generated entry point.", "namespace Gen;", "", "public static class Program", "{",
             "    public static void Main()", "    {", "        long sum = 0;"]
    lines += [f"        sum = (sum + M{i:04d}.Run({i})) % {MOD};" for i in range(n)]
    lines += ["        System.Console.WriteLine(sum);", "    }", "}"]
    with open(os.path.join(out, "Program.cs"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")


def go(out, n, k):
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, "go.mod"), "w", encoding="utf-8", newline="\n") as f:
        f.write("module gen\n\ngo 1.26\n")
    for i in range(n):
        d = os.path.join(out, name(i))
        os.makedirs(d, exist_ok=True)
        lines = [f"// Generated module {i} of {n}.", f"package {name(i)}", ""]
        if i > 0:
            lines += [f'import "gen/{name(i - 1)}"', ""]
        lines += ["type R struct {", "\tA int64", "\tB int64", "}", ""]
        lines += ["func Leaf(x int64) int64 {", f"\treturn (x*7 + {i}) % {MOD}", "}", ""]
        for j in range(k):
            add, c = body_values(i, j)
            prev = f"f{j - 1}(x)" if j > 0 else (f"{name(i - 1)}.Leaf(x)" if i > 0 else "0")
            lines += [
                f"func f{j}(x int64) int64 {{",
                f"\tacc := x + {add}",
                "\tvar k int64 = 0",
                "\tfor k < 4 {",
                "\t\tif acc%3 == 0 {",
                "\t\t\tacc = acc*5 + k",
                "\t\t} else {",
                f"\t\t\tacc = acc*3 + {c}",
                "\t\t}",
                f"\t\tacc = acc % {MOD}",
                "\t\tk += 1",
                "\t}",
                "\tr := &R{A: acc, B: k}",
                "\txs := []int64{}",
                "\txs = append(xs, r.A)",
                "\txs = append(xs, r.B)",
                f"\treturn (xs[0] + xs[1] + {prev}) % {MOD}",
                "}",
                "",
            ]
        lines += ["func Run(x int64) int64 {", f"\treturn f{k - 1}(x)", "}"]
        with open(os.path.join(d, f"{name(i)}.go"), "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(lines) + "\n")
    lines = ["// Generated entry point.", "package main", "", "import (", '\t"fmt"']
    lines += [f'\t"gen/{name(i)}"' for i in range(n)]
    lines += [")", "", "func main() {", "\tvar sum int64 = 0"]
    lines += [f"\tsum = (sum + {name(i)}.Run({i})) % {MOD}" for i in range(n)]
    lines += ["\tfmt.Println(sum)", "}"]
    with open(os.path.join(out, "main.go"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")


def c(out, n, k):
    os.makedirs(out, exist_ok=True)
    for i in range(n):
        with open(os.path.join(out, f"{name(i)}.h"), "w", encoding="utf-8", newline="\n") as f:
            f.write(f"#ifndef GEN_{name(i).upper()}_H\n#define GEN_{name(i).upper()}_H\n#include <stdint.h>\n\n"
                    f"int64_t leaf{i}(int64_t x);\nint64_t run{i}(int64_t x);\n\n#endif\n")
        lines = [f"/* Generated module {i} of {n}. */", f'#include "{name(i)}.h"']
        if i > 0:
            lines += [f'#include "{name(i - 1)}.h"']
        lines += ["", f"typedef struct R{i} {{", "    int64_t a;", "    int64_t b;", f"}} R{i};", ""]
        lines += [f"int64_t leaf{i}(int64_t x) {{", f"    return (x * 7 + {i}) % {MOD};", "}", ""]
        for j in range(k):
            add, cc = body_values(i, j)
            prev = f"f{i}_{j - 1}(x)" if j > 0 else (f"leaf{i - 1}(x)" if i > 0 else "0")
            lines += [
                f"static int64_t f{i}_{j}(int64_t x) {{",
                f"    int64_t acc = x + {add};",
                "    int64_t k = 0;",
                "    while (k < 4) {",
                "        if (acc % 3 == 0) {",
                "            acc = acc * 5 + k;",
                "        } else {",
                f"            acc = acc * 3 + {cc};",
                "        }",
                f"        acc = acc % {MOD};",
                "        k += 1;",
                "    }",
                f"    R{i} r = {{ acc, k }};",
                "    int64_t xs[2];",
                "    xs[0] = r.a;",
                "    xs[1] = r.b;",
                f"    return (xs[0] + xs[1] + {prev}) % {MOD};",
                "}",
                "",
            ]
        lines += [f"int64_t run{i}(int64_t x) {{", f"    return f{i}_{k - 1}(x);", "}"]
        with open(os.path.join(out, f"{name(i)}.c"), "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(lines) + "\n")
    lines = ["/* Generated entry point. */", "#include <stdio.h>", "#include <inttypes.h>"]
    lines += [f'#include "{name(i)}.h"' for i in range(n)]
    lines += ["", "int main(void) {", "    int64_t sum = 0;"]
    lines += [f"    sum = (sum + run{i}({i})) % {MOD};" for i in range(n)]
    lines += ['    printf("%" PRId64 "\\n", sum);', "    return 0;", "}"]
    with open(os.path.join(out, "main.c"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    with open(os.path.join(out, "Makefile"), "w", encoding="utf-8", newline="\n") as f:
        f.write("CC ?= cc\nOPT ?= -O0\nSRCS := $(wildcard *.c)\nOBJS := $(SRCS:.c=.o)\n\n"
                "gen: $(OBJS)\n\t$(CC) $(OPT) -o $@ $(OBJS)\n\n%.o: %.c $(wildcard *.h)\n\t$(CC) -std=c11 $(OPT) -c $< -o $@\n\n"
                "clean:\n\trm -f $(OBJS) gen\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("out")
    parser.add_argument("--modules", type=int, required=True)
    parser.add_argument("--functions", type=int, required=True)
    args = parser.parse_args()
    if os.path.exists(args.out):
        shutil.rmtree(args.out)
    for language, writer in [("froglet", froglet), ("rust", rust), ("csharp", csharp), ("go", go), ("c", c)]:
        writer(os.path.join(args.out, language), args.modules, args.functions)


if __name__ == "__main__":
    main()
