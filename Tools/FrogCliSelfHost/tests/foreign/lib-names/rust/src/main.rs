use names::{Action, Error, Given, Kind, Native, Object, Path, Reader, Text, Value};

fn main() -> Result<(), Error> {
    let held = Object::new()?;
    held.set_handle(4);
    println!("{} {} {} {}", names::call(1, 2, 3)?, Object::make(9)?, held.object()?, names::Box::new(&held)?.to_string()?);
    let path = Path { r#type: "x".into(), self_: 5, class: 1 };
    println!("{} {}", names::bytes(&[1, 2], &[("a".to_string(), 1)].into(), Some(&path), b"abc")?, names::bytes(&[], &[].into(), None, &[])?);
    let text = Text { value: vec![1, 2, 3], from: Path { r#type: "ab".into(), self_: 0, class: 0 } };
    println!("{}", names::each(|count, text| Ok(count * 10 + text.len() as i64), &text, Value { out: 7, own: true })?);
    println!("{} {}", names::keep(|| Ok(None), &held)?.object()?, names::keep(|| Ok(Some(Object::new()?)), &held)?.object()?);
    let then = |action| Action::Then(std::boxed::Box::new(action));
    println!("{} {} {}", names::go(&Action::Go(Kind::Some))? == then(Action::Go(Kind::Some)), names::go(&Action::Stop)? == then(Action::Stop), names::go(&Action::None)? == then(Action::None));
    let options = |some| names::options(&names::Option { some, r#box: vec![] });
    println!("{} {} {}", options(Some(3))?.len(), options(Some(3))?[1].r#box[0].some.unwrap(), options(None)?[0].some.is_none());
    let (given, native) = (Given::new()?, Native::new()?);
    let short = |name: String| name.split('(').next().unwrap().to_string();
    println!("{} {} {} {}", names::name("x", Kind::Default, 1)?, names::self_(&Reader::new()?, true, 0.5)?, short(format!("{given:?}")), short(format!("{native:?}")));
    Ok(())
}
