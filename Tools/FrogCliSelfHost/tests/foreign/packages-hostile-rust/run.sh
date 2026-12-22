source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
traps() {
    mkdir .cargo
    printf '[build]\nrustc = "trap.sh"\nrustc-wrapper = "./trap.sh"\n[registry]\nglobal-credential-providers = ["./trap.sh"]\n' > .cargo/config.toml
    printf '[toolchain]\npath = "%s"\n' "$PWD" > rust-toolchain.toml
}
attack rust tiny-words
