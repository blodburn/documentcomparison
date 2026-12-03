//! DOCX table/row/cell lineage correspondence port from MatchStructuredUnits.
//! Input cells carry C#-normalized body keys and original table/row indices.
//! This Rust matcher only matches table cells to table cells, using unique
//! row/cell content as anchors and equal-length monotonic gaps positionally.
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, BTreeSet, HashMap, HashSet};

const MAX_CELLS: usize = 4_096;
// Keep the worst-case table-candidate count within the previous 256-cell
// envelope; a document with a few large tables needs no dense scoring.
const MAX_TABLE_PAIRS: usize = 65_536;
const MAX_KEY_INTERSECTION_PROBES: usize = 262_144;
#[derive(Debug, Deserialize, Clone)]
#[serde(rename_all = "camelCase")]
pub struct Cell {
    pub index: usize,
    pub table: i32,
    pub row: i32,
    pub key: String,
}
#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Input {
    pub old: Vec<Cell>,
    pub new: Vec<Cell>,
}
#[derive(Debug, Clone, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Pair {
    pub base: usize,
    pub other: usize,
}
#[derive(Debug, Serialize)]
pub struct Result {
    pub pairs: Vec<Pair>,
}
pub fn validate(v: &Input) -> bool {
    if v.old.len() > MAX_CELLS
        || v.new.len() > MAX_CELLS
        || !v
            .old
            .iter()
            .chain(&v.new)
            .all(|c| c.index < 10_000 && c.table >= 0 && c.row >= 0 && c.key.len() <= 16_384)
    {
        return false;
    }
    let counts = |cells: &[Cell]| {
        (
            cells.iter().map(|c| c.index).collect::<HashSet<_>>().len(),
            cells.iter().map(|c| c.table).collect::<HashSet<_>>().len(),
        )
    };
    let (old_indexes, old_tables) = counts(&v.old);
    let (new_indexes, new_tables) = counts(&v.new);
    old_indexes == v.old.len()
        && new_indexes == v.new.len()
        && old_tables.saturating_mul(new_tables) <= MAX_TABLE_PAIRS
        && v.old
            .len()
            .saturating_mul(new_tables)
            .min(v.new.len().saturating_mul(old_tables))
            <= MAX_KEY_INTERSECTION_PROBES
}

fn unique_positions<'a>(keys: &[&'a str]) -> HashMap<&'a str, Option<usize>> {
    let mut positions = HashMap::with_capacity(keys.len());
    for (i, &key) in keys.iter().enumerate() {
        if !key.is_empty() {
            positions
                .entry(key)
                .and_modify(|p| *p = None)
                .or_insert(Some(i));
        }
    }
    positions
}

fn pair_group(old: &[&str], new: &[&str]) -> Vec<(usize, usize)> {
    let old_positions = unique_positions(old);
    let new_positions = unique_positions(new);
    let mut matched = Vec::new();
    let mut available_new: BTreeSet<_> = (0..new.len()).collect();
    // Enumerate old source order to preserve the canonical anchor order.
    for (i, key) in old.iter().enumerate() {
        if old_positions.get(key) == Some(&Some(i))
            && let Some(Some(j)) = new_positions.get(key)
        {
            matched.push((i, *j));
            available_new.remove(j);
        }
    }

    // Sentinel offsets encode each exclusive preceding anchor as start+1;
    // the old gaps are disjoint, even when their paired new gaps overlap.
    let mut anchors = Vec::with_capacity(matched.len() + 2);
    anchors.push((0, 0));
    anchors.extend(matched.iter().map(|&(i, j)| (i + 1, j + 1)));
    anchors.push((old.len() + 1, new.len() + 1));
    for window in anchors.windows(2) {
        let (old_start, new_start) = window[0];
        let (old_end, new_end) = (window[1].0 - 1, window[1].1 - 1);
        if new_end < new_start || old_end <= old_start {
            continue;
        }
        let old_count = old_end - old_start;
        // Check at most one more than the old gap length: no matches when
        // cardinalities differ, and an overlapped new range is never rescanned
        // without a proportional source gap to pay for it.
        let new_gap: Vec<_> = available_new
            .range(new_start..new_end)
            .take(old_count + 1)
            .copied()
            .collect();
        if new_gap.len() != old_count {
            continue;
        }
        for (i, j) in (old_start..old_end).zip(new_gap) {
            available_new.remove(&j);
            matched.push((i, j));
        }
    }
    matched
}

struct Table<'a> {
    cells: Vec<&'a Cell>,
}
impl<'a> Table<'a> {
    fn rows(&self) -> Vec<Vec<&'a Cell>> {
        let mut groups: BTreeMap<i32, Vec<&Cell>> = BTreeMap::new();
        for &c in &self.cells {
            groups.entry(c.row).or_default().push(c);
        }
        groups.into_values().collect()
    }
    fn keys(&self) -> HashSet<&'a str> {
        self.cells
            .iter()
            .map(|c| c.key.as_str())
            .filter(|v| !v.is_empty())
            .collect()
    }
}
fn tables(items: &[Cell]) -> Vec<Table<'_>> {
    let mut grouped: BTreeMap<i32, Vec<&Cell>> = BTreeMap::new();
    for cell in items {
        grouped.entry(cell.table).or_default().push(cell);
    }
    grouped.into_values().map(|cells| Table { cells }).collect()
}
pub fn match_tables(v: &Input) -> Result {
    let a = tables(&v.old);
    let b = tables(&v.new);
    let old_table_keys: Vec<_> = a.iter().map(Table::keys).collect();
    let new_table_keys: Vec<_> = b.iter().map(Table::keys).collect();
    let mut candidates = vec![];
    for (i, oa) in old_table_keys.iter().enumerate() {
        for (j, nb) in new_table_keys.iter().enumerate() {
            let shared = oa.intersection(nb).count();
            let overlap = if oa.is_empty() && nb.is_empty() {
                1.0
            } else {
                shared as f64 / oa.len().max(nb.len()) as f64
            };
            if overlap < 0.20 && !(a.len() == 1 && b.len() == 1) {
                continue;
            }
            candidates.push((i, j, overlap + if i == j { 0.01 } else { 0.0 }));
        }
    }
    candidates.sort_by(|x, y| {
        y.2.total_cmp(&x.2)
            .then_with(|| x.0.abs_diff(x.1).cmp(&y.0.abs_diff(y.1)))
            .then_with(|| x.0.cmp(&y.0))
            .then_with(|| x.1.cmp(&y.1))
    });
    let mut used_a = HashSet::new();
    let mut used_b = HashSet::new();
    let mut pairs = vec![];
    for (i, j, _) in candidates {
        if used_a.contains(&i) || used_b.contains(&j) {
            continue;
        }
        used_a.insert(i);
        used_b.insert(j);
        let old_rows = a[i].rows();
        let new_rows = b[j].rows();
        let rowkey = |cells: &Vec<&Cell>| {
            cells
                .iter()
                .map(|c| c.key.as_str())
                .collect::<Vec<_>>()
                .join("¦")
        };
        let old_keys = old_rows.iter().map(&rowkey).collect::<Vec<_>>();
        let new_keys = new_rows.iter().map(&rowkey).collect::<Vec<_>>();
        let old_row_keys: Vec<_> = old_keys.iter().map(String::as_str).collect();
        let new_row_keys: Vec<_> = new_keys.iter().map(String::as_str).collect();
        for (ar, br) in pair_group(&old_row_keys, &new_row_keys) {
            let old_cells = &old_rows[ar];
            let new_cells = &new_rows[br];
            let old_keys = old_cells.iter().map(|c| c.key.as_str()).collect::<Vec<_>>();
            let new_keys = new_cells.iter().map(|c| c.key.as_str()).collect::<Vec<_>>();
            for (ac, bc) in pair_group(&old_keys, &new_keys) {
                pairs.push(Pair {
                    base: old_cells[ac].index,
                    other: new_cells[bc].index,
                });
            }
        }
    }
    pairs.sort_by_key(|p| p.base);
    Result { pairs }
}
#[cfg(test)]
mod tests {
    use super::*;
    fn c(i: usize, t: i32, r: i32, k: &str) -> Cell {
        Cell {
            index: i,
            table: t,
            row: r,
            key: k.into(),
        }
    }
    fn pair_reference(old: &[&str], new: &[&str]) -> Vec<(usize, usize)> {
        let mut pairs = vec![];
        let mut used = HashSet::new();
        for (i, &key) in old.iter().enumerate() {
            if key.is_empty()
                || old.iter().filter(|&&x| x == key).count() != 1
                || new.iter().filter(|&&x| x == key).count() != 1
            {
                continue;
            }
            let j = new.iter().position(|&x| x == key).unwrap();
            pairs.push((i, j));
            used.insert(j);
        }
        let mut anchors = vec![(0, 0)];
        anchors.extend(pairs.iter().map(|&(a, b)| (a + 1, b + 1)));
        anchors.push((old.len() + 1, new.len() + 1));
        for w in anchors.windows(2) {
            let (a, b) = w[0];
            let (x, y) = (w[1].0 - 1, w[1].1 - 1);
            if y < b {
                continue;
            }
            let old_gap: Vec<_> = (a..x)
                .filter(|i| !pairs.iter().any(|p| p.0 == *i))
                .collect();
            let new_gap: Vec<_> = (b..y).filter(|j| !used.contains(j)).collect();
            if old_gap.len() == new_gap.len() {
                for (i, j) in old_gap.into_iter().zip(new_gap) {
                    used.insert(j);
                    pairs.push((i, j));
                }
            }
        }
        pairs
    }

    #[test]
    fn indexed_pairing_matches_reference_for_all_small_ambiguous_groups() {
        let mut inputs = vec![vec![]];
        for size in 1..=4 {
            for mut n in 0..4_usize.pow(size) {
                let mut keys = vec![];
                for _ in 0..size {
                    keys.push(["", "항", "목", "z"][n % 4]);
                    n /= 4;
                }
                inputs.push(keys);
            }
        }
        for old in &inputs {
            for new in &inputs {
                assert_eq!(
                    pair_group(old, new),
                    pair_reference(old, new),
                    "{old:?} -> {new:?}"
                );
            }
        }
    }

    #[test]
    fn matches_parser_sized_single_table_but_bounds_many_table_candidates() {
        let old: Vec<_> = (0..MAX_CELLS)
            .map(|i| c(i, 0, (i / 4) as i32, &format!("K{i:04}")))
            .collect();
        let new = old
            .iter()
            .map(|u| {
                let row = MAX_CELLS / 4 - 1 - u.row as usize;
                c(row * 4 + u.index % 4, 0, row as i32, &u.key)
            })
            .collect();
        let request = Input { old, new };
        assert!(validate(&request));
        let result = match_tables(&request);
        assert_eq!(result.pairs.len(), MAX_CELLS);
        assert!(
            result
                .pairs
                .iter()
                .all(|p| p.other == (MAX_CELLS / 4 - 1 - p.base / 4) * 4 + p.base % 4)
        );
        let many_old = (0..257).map(|i| c(i, i as i32, 0, "X")).collect();
        let many_new = (0..256).map(|i| c(i, i as i32, 0, "X")).collect();
        assert!(!validate(&Input {
            old: many_old,
            new: many_new
        }));
    }

    #[test]
    fn moved_unique_rows_and_inserted_columns() {
        let input = Input {
            old: vec![
                c(0, 0, 0, "name"),
                c(1, 0, 0, "value"),
                c(2, 0, 1, "A"),
                c(3, 0, 1, "1"),
                c(4, 0, 2, "B"),
                c(5, 0, 2, "2"),
            ],
            new: vec![
                c(0, 0, 0, "name"),
                c(1, 0, 0, "value"),
                c(2, 0, 1, "B"),
                c(3, 0, 1, "2"),
                c(4, 0, 2, "A"),
                c(5, 0, 2, "1"),
            ],
        };
        let result = match_tables(&input);
        assert_eq!(
            result
                .pairs
                .iter()
                .map(|x| (x.base, x.other))
                .collect::<Vec<_>>(),
            vec![(0, 0), (1, 1), (2, 4), (3, 5), (4, 2), (5, 3)]
        );
    }
    #[test]
    fn duplicated_ambiguous_cells_never_match_through_new_column() {
        let input = Input {
            old: vec![c(0, 0, 0, "X"), c(1, 0, 0, "X")],
            new: vec![c(0, 0, 0, "X"), c(1, 0, 0, "new"), c(2, 0, 0, "X")],
        };
        assert!(match_tables(&input).pairs.is_empty());
    }
}
