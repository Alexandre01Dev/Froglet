// text, Rust: `trim` and the substring are borrowed `&str` views into the sentence, nothing copied (the optimised
// C's views); `to_uppercase` and `replace` build new `String`s, and `find`, `starts_with` and `ends_with` read in
// place. The sentence is ASCII, so byte offsets and lengths are character offsets and lengths.

pub fn kernel(iterations: i64) -> i64 {
    let sentence = "  The quick frog jumps over the lazy toad  ";
    let mut checksum: i64 = 0;
    for index in 0..iterations {
        let trimmed = sentence.trim();
        let start = (index % 20) as usize;
        let word = &trimmed[start..start + 5];
        let upper = word.to_uppercase();
        let swapped = trimmed.replace("frog", "newt");
        checksum += upper.len() as i64 + swapped.find("newt").map_or(-1, |position| position as i64);
        if trimmed.starts_with("The") {
            checksum += 1;
        }
        if upper.ends_with('O') {
            checksum += 2;
        }
    }
    checksum
}
