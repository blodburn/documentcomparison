//! Join nearby deletion + insertion events into a replacement.
//!
//! This is the exact selection contract of C#
//! NativeComparisonEngine.CoalesceLocationReplacements. Original UTF-16
//! lexical classification and CanonicalVisibleText normalization are
//! supplied to Rust as a stable lexical compatibility boundary.
use serde::{Deserialize, Serialize};
use std::collections::{HashMap, HashSet};

const MAX_MARKERS: usize = 8192;
const MAX_ENDPOINT: i32 = 10_000_000;
// The doubled tolerance is at most 56, even for same-structure markers.
const MAX_TOLERANCE: i32 = 56;

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Marker {
    pub index: usize,
    pub kind: String,
    pub part: String,
    pub visible: String,
    pub lexical: bool,
    pub text_length: usize,
    pub item_order: i32,
    pub old_start: i32,
    pub old_end: i32,
    pub new_start: i32,
    pub new_end: i32,
}

#[derive(Debug, Deserialize)]
pub struct Input {
    pub markers: Vec<Marker>,
}

#[derive(Debug, PartialEq, Eq, Serialize)]
pub struct Pair {
    pub deletion: usize,
    pub addition: usize,
}

#[derive(Debug, Serialize)]
pub struct Result {
    pub pairs: Vec<Pair>,
}

pub fn validate(v: &Input) -> bool {
    v.markers.len() <= MAX_MARKERS
        && v.markers.iter().all(|m| {
            (m.kind == "delete" || m.kind == "add")
                && m.index <= i32::MAX as usize
                && m.text_length <= 131_072
                && m.part.len() <= 512
                && m.visible.len() <= 131_072
                && [m.old_start, m.old_end, m.new_start, m.new_end]
                    .iter()
                    .all(|&x| (-1..=MAX_ENDPOINT).contains(&x))
        })
        && v.markers
            .iter()
            .map(|m| m.index)
            .collect::<HashSet<_>>()
            .len()
            == v.markers.len()
}

fn span_distance(pos: i32, start: i32, end: i32) -> i32 {
    let lo = start.min(end);
    let hi = start.max(end);
    if (lo..=hi).contains(&pos) {
        0
    } else {
        (pos - lo).abs().min((pos - hi).abs())
    }
}

pub fn select(v: &Input) -> Result {
    let deletes: Vec<_> = v
        .markers
        .iter()
        .filter(|m| {
            m.kind == "delete" && m.lexical && m.old_end > m.old_start && m.new_end == m.new_start
        })
        .collect();
    let mut adds_by_part: HashMap<&str, Vec<&Marker>> = HashMap::new();
    for a in &v.markers {
        if a.kind == "add" && a.lexical && a.old_end == a.old_start && a.new_end > a.new_start {
            adds_by_part.entry(&a.part).or_default().push(a);
        }
    }
    for adds in adds_by_part.values_mut() {
        adds.sort_unstable_by_key(|a| a.old_start);
    }

    let mut candidates = Vec::with_capacity(deletes.len());
    for d in deletes {
        let Some(adds) = adds_by_part.get(d.part.as_str()) else {
            continue;
        };
        let start = adds.partition_point(|a| a.old_start < d.old_start - MAX_TOLERANCE);
        let end = adds.partition_point(|a| a.old_start <= d.old_end + MAX_TOLERANCE);
        let mut best = None;
        for a in &adds[start..end] {
            if d.visible == a.visible {
                continue;
            }
            let old_dist = span_distance(a.old_start, d.old_start, d.old_end);
            let new_dist = span_distance(d.new_start, a.new_start, a.new_end);
            let tol = (0.1 * (d.text_length + a.text_length) as f64).round_ties_even() as i32;
            let tolerance = 6.max(tol.min(28));
            let same_struct = d.item_order == a.item_order;
            if (old_dist > tolerance || new_dist > tolerance)
                && (!same_struct || old_dist > tolerance * 2 || new_dist > tolerance * 2)
            {
                continue;
            }
            let score = old_dist + new_dist - if same_struct { 4 } else { 0 };
            let key = (score, d.index, a.index);
            if best.is_none_or(|current| key < current) {
                best = Some(key);
            }
        }
        // The original greedy loop consumes a deletion on its first
        // candidate even when that candidate's addition is already in use.
        // Later candidates for that deletion cannot affect the result.
        if let Some(key) = best {
            candidates.push(key);
        }
    }
    candidates.sort_unstable();
    let mut used_a = HashSet::new();
    let mut pairs = Vec::new();
    for (_, deletion, addition) in candidates {
        if used_a.insert(addition) {
            pairs.push(Pair { deletion, addition });
        }
    }
    pairs.sort_by_key(|x| x.deletion);
    Result { pairs }
}

#[cfg(test)]
mod tests {
    use super::*;
    fn m(index: usize, kind: &str, visible: &str, old: (i32, i32), new: (i32, i32)) -> Marker {
        Marker {
            index,
            kind: kind.to_string(),
            part: "body".into(),
            visible: visible.into(),
            lexical: true,
            text_length: 8,
            item_order: 0,
            old_start: old.0,
            old_end: old.1,
            new_start: new.0,
            new_end: new.1,
        }
    }
    #[test]
    fn large_sparse_corpus_preserves_pairs_above_old_index_limit() {
        let mut markers = Vec::new();
        for i in 0..2500 {
            let pos = 1_100_000 + 200 * i as i32;
            let index = 5000 + i * 2;
            markers.push(m(index, "delete", "old", (pos, pos + 3), (pos, pos)));
            markers.push(m(index + 1, "add", "new", (pos, pos), (pos, pos + 3)));
        }
        let input = Input { markers };
        assert!(validate(&input));
        let pairs = select(&input).pairs;
        assert_eq!(pairs.len(), 2500);
        for (i, pair) in pairs.iter().enumerate() {
            assert_eq!(pair.deletion, 5000 + i * 2);
            assert_eq!(pair.addition, 5001 + i * 2);
        }
    }

    #[test]
    fn merges_simple_replace() {
        let v = Input {
            markers: vec![
                m(0, "delete", "old", (10, 14), (10, 10)),
                m(1, "add", "new", (10, 10), (10, 15)),
            ],
        };
        assert_eq!(
            select(&v).pairs,
            vec![Pair {
                deletion: 0,
                addition: 1
            }]
        );
    }
    #[test]
    fn refuses_semantic_equal_and_distant_edits() {
        let v = Input {
            markers: vec![
                m(0, "delete", "same", (10, 14), (10, 10)),
                m(1, "add", "same", (10, 10), (10, 15)),
                m(2, "add", "far", (100, 100), (100, 105)),
            ],
        };
        assert!(select(&v).pairs.is_empty());
    }
    #[test]
    fn matches_non_greedy_add_without_reusing_deletions() {
        let v = Input {
            markers: vec![
                m(0, "delete", "a", (10, 14), (20, 20)),
                m(1, "delete", "b", (13, 17), (20, 20)),
                m(2, "add", "c", (10, 10), (20, 25)),
            ],
        };
        let pairs = select(&v).pairs;
        assert_eq!(pairs.len(), 1);
        assert_eq!(pairs[0].addition, 2);
    }
}
