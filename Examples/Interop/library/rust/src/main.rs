// frog build --lib --for rust scoring.flet && cargo run --manifest-path rust/Cargo.toml
use scoring::{Card, Jump, podium};

fn main() -> Result<(), scoring::Error> {
    let (kim, lou) = (Card::new("Kim")?, Card::new("Lou")?);
    println!("{} points for {} {:?}", kim.add(Jump { distance: 120, height: 30, clean: true })?, kim.player(), kim.medal()?);
    lou.add(Jump { distance: 80, height: 5, clean: false })?;
    println!("the best first: {:?}", podium(&[lou.clone(), kim])?);
    if let Err(foul) = lou.add(Jump { distance: -5, height: 0, clean: false }) {
        println!("{foul}");
    }
    Ok(())
}
