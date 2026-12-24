use twice::{Box, Error, Tall, Wide};

fn main() -> Result<(), Error> {
    let boxed = Box::new(1)?;
    let tall = Tall::new(2)?;
    boxed.set_value(5);
    let server = twice::server()?;
    println!("{} {} {} {}{}", twice::max_height()?, twice::max_height2()?, twice::usage(1, 2)?, server.port_number, server.port_number2);
    println!("{} {} {} {} {} {} {}", boxed.value(), boxed.set_value2(4)?, boxed.value(), boxed.get_value()?, tall.max_height()?, tall.max_height2()?, Wide::new()?.as_wide2()?);
    println!("{}{}{}", twice::mixed(twice::RgbColor2 { red: 1, blue: 2 })?.red, twice::IOBox::new()?.size()?, twice::larger(&twice::IoBox2::new()?)?.twice()?);
    Ok(())
}
