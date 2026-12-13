# The kernels of ../numeric.flet in Julia, on the same data, timed the same way: each kernel runs `rounds` times in
# this process and the median is printed in ms with the checksum. Two versions of each: "plain", the loop as one
# writes it first (bounds checked, strict float order), and "tuned", with @inbounds and @simd as a Julia expert
# would write it. Run: julia --startup-file=no -O3 numeric.jl [plain|tuned]

const MODE = length(ARGS) > 0 ? ARGS[1] : "plain"
const TUNED = MODE == "tuned"

median_ms(times) = sort(times)[div(length(times), 2) + 1]
report(name, times, check) = println(name, "\t", median_ms(times), "\t", check)

function sum_int_plain(xs::Vector{Int})
    s = 0
    for x in xs
        s += x
    end
    s
end
function sum_int_tuned(xs::Vector{Int})
    s = 0
    @inbounds @simd for i in eachindex(xs)
        s += xs[i]
    end
    s
end

function scale_int_plain(ys, xs)
    for i in 1:length(ys)
        ys[i] = xs[i] * 3
    end
end
function scale_int_tuned(ys, xs)
    @inbounds @simd for i in eachindex(ys)
        ys[i] = xs[i] * 3
    end
end

function axpy_plain(ys, xs, k)
    for i in 1:length(ys)
        ys[i] = ys[i] + k * xs[i]
    end
end
function axpy_tuned(ys, xs, k)
    @inbounds @simd for i in eachindex(ys)
        ys[i] = ys[i] + k * xs[i]
    end
end

function dot_plain(xs, ys)
    s = 0.0
    for i in 1:length(xs)
        s += xs[i] * ys[i]
    end
    s
end
function dot_tuned(xs, ys)
    s = 0.0
    @inbounds @simd for i in eachindex(xs)
        s += xs[i] * ys[i]
    end
    s
end

function blur_plain(dst, src)
    for i in 3:length(src) - 2
        dst[i] = (src[i - 2] + src[i - 1] + src[i] + src[i + 1] + src[i + 2]) * 0.2
    end
end
function blur_tuned(dst, src)
    @inbounds @simd for i in 3:length(src) - 2
        dst[i] = (src[i - 2] + src[i - 1] + src[i] + src[i + 1] + src[i + 2]) * 0.2
    end
end

# Flattened n×n grid, row-major as in Froglet; index c is 0-based there, c + 1 here.
function jacobi_plain(dst, src, n)
    for y in 1:n - 2
        row = y * n
        for x in 1:n - 2
            c = row + x + 1
            dst[c] = 0.25 * (src[c - 1] + src[c + 1] + src[c - n] + src[c + n])
        end
    end
end
function jacobi_tuned(dst, src, n)
    @inbounds for y in 1:n - 2
        row = y * n
        @simd for x in 1:n - 2
            c = row + x + 1
            dst[c] = 0.25 * (src[c - 1] + src[c + 1] + src[c - n] + src[c + n])
        end
    end
end

function matmul_plain(c, a, b, n)
    for i in 0:n - 1, k in 0:n - 1
        aik = a[i * n + k + 1]
        for j in 0:n - 1
            c[i * n + j + 1] = c[i * n + j + 1] + aik * b[k * n + j + 1]
        end
    end
end
function matmul_tuned(c, a, b, n)
    @inbounds for i in 0:n - 1, k in 0:n - 1
        aik = a[i * n + k + 1]
        @simd for j in 0:n - 1
            c[i * n + j + 1] = c[i * n + j + 1] + aik * b[k * n + j + 1]
        end
    end
end

function mandelbrot(size, limit)
    inside = 0
    for py in 0:size - 1
        ci = py * 2.0 / size - 1.0
        for px in 0:size - 1
            cr = px * 3.0 / size - 2.0
            zr = 0.0; zi = 0.0; k = 0
            while k < limit && zr * zr + zi * zi <= 4.0
                t = zr * zr - zi * zi + cr
                zi = 2.0 * zr * zi + ci
                zr = t
                k += 1
            end
            k == limit && (inside += 1)
        end
    end
    inside
end

filled_ints(n) = [i % 97 for i in 0:n - 1]
filled_floats(n, period, step) = [(i % period) * step for i in 0:n - 1]

function timed(f, rounds)
    times = Float64[]
    local result
    for _ in 1:rounds
        t0 = time_ns()
        result = f()
        push!(times, (time_ns() - t0) / 1e6)
    end
    times, result
end

function main()
    rounds = 31
    n = 1_000_000
    ints = filled_ints(n); scaled = filled_ints(n)
    xs = filled_floats(n, 13, 0.5); ys = filled_floats(n, 7, 0.25)
    src = filled_floats(n, 13, 0.5); dst = filled_floats(n, 13, 0.5)
    grid = 512
    ga = filled_floats(grid * grid, 11, 0.125); gb = filled_floats(grid * grid, 11, 0.125)
    side = 128
    ma = filled_floats(side * side, 5, 0.5); mb = filled_floats(side * side, 3, 0.25); mc = filled_floats(side * side, 1, 0.0)
    sum_int = TUNED ? sum_int_tuned : sum_int_plain
    scale_int = TUNED ? scale_int_tuned : scale_int_plain
    axpy = TUNED ? axpy_tuned : axpy_plain
    dot = TUNED ? dot_tuned : dot_plain
    blur = TUNED ? blur_tuned : blur_plain
    jacobi = TUNED ? jacobi_tuned : jacobi_plain
    matmul = TUNED ? matmul_tuned : matmul_plain

    t, c = timed(() -> sum_int(ints), rounds); report("sum-int", t, c)
    t, _ = timed(() -> scale_int(scaled, ints), rounds); report("scale-int", t, sum_int(scaled))
    t, _ = timed(() -> axpy(ys, xs, 0.000001), rounds); report("axpy", t, dot_plain(ys, ys))
    t, c = timed(() -> dot(xs, ys), rounds); report("dot", t, c)
    t, c = timed(() -> sum(xs), rounds); report("sum-float", t, c)
    t, _ = timed(() -> blur(dst, src), rounds); report("blur", t, dst[div(n, 2) + 1])
    t, _ = timed(() -> (jacobi(gb, ga, grid); jacobi(ga, gb, grid)), rounds); report("jacobi", t, ga[div(grid * grid, 2) + div(grid, 2) + 1])
    t, _ = timed(() -> matmul(mc, ma, mb, side), 11); report("matmul", t, mc[div(side * side, 2) + 1])
    t, c = timed(() -> mandelbrot(256, 100), 11); report("mandelbrot", t, c)
end

main()
