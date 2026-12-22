# Shaders put together like components: `.dew` files

DEW is the shader language of Froglet. The guide is `Docs/froglet/shader.md`.

| File | Shows |
|---|---|
| `noise.dew` | a shader that gives a value, and a small helper |
| `sea.dew` | `Waves` and `Foam`, put together in `Ocean`; `Mask`, which has two slots to fill |
| `land.dew` | the ground, a light and a fog |
| `world.dew` | `World`: one shader over all the others |
| `lamps.dew` | a list of structs as a value: up to four lamps |
| `blur.dew` | an effect, which reads the finished picture |
| `main.flet` | what a program sees of them, without a graphics card |

## Look at the result

    frog dew world.dew World          the merged GLSL, with your names and the file and line of each part
    frog dew world.dew --targets      which graphics APIs it is right for

## Run it

    frog run main.flet

prints `expected.txt`.
