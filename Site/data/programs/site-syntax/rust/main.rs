macro_rules! rewards {
    ($(drop $name:ident at level $level:literal chance $chance:literal %)*) => {
        $(fn $name(level: i64, roll: i64) -> bool {
            level >= $level && (0..100).contains(&roll) && roll < $chance
        })*
    };
}

rewards! {
    drop ruby at level 5 chance 20%
    drop crown at level 10 chance 3%
}

fn main() {
    println!("{}", ruby(5, 19));
    println!("{}", ruby(5, 20));
    println!("{}", crown(9, 0));
}
