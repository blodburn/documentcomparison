//! Full legal article lineage features derived from original unit text.
//! No C#-calculated title/body similarity scores cross this API.
use crate::{doc_normalize, doc_unit_lineage};
use regex::Regex;
use serde::Deserialize;
use std::collections::{HashMap, HashSet};
use std::sync::LazyLock;
static CONCEPT: LazyLock<Regex> = LazyLock::new(|| Regex::new(r"[A-Za-z]+|[가-힣]+").unwrap());
static WORD: LazyLock<Regex> =
    LazyLock::new(|| Regex::new(r"[가-힣A-Za-z]+|\d+(?:,\d{3})*(?:\.\d+)?%?").unwrap());
static TOKEN: LazyLock<Regex> = LazyLock::new(|| Regex::new(r"[가-힣A-Za-z0-9_]+|[^\s]").unwrap());
static NUMERIC: LazyLock<Regex> = LazyLock::new(|| Regex::new(r"(?m)^\s*\d+\s*[.)]\s*").unwrap());
static KOREAN: LazyLock<Regex> =
    LazyLock::new(|| Regex::new(r"(?m)^\s*[가-하]\s*[.)]\s*").unwrap());
#[derive(Debug, Deserialize, Clone)]
pub struct RawUnit {
    pub kind: String,
    pub number: String,
    pub title: String,
    pub header: String,
    pub body: String,
}
#[derive(Debug, Deserialize)]
pub struct Input {
    pub old: Vec<RawUnit>,
    pub new: Vec<RawUnit>,
}
const MAX_SPARSE_UNITS: usize = 4_096;
const MAX_SPARSE_BODY: usize = 4_096;
const MAX_DENSE_BODY: usize = 512;

fn dense_budget(v: &Input) -> bool {
    let n = v.old.len();
    let m = v.new.len();
    if n <= 48
        && m <= 48
        && n.saturating_mul(m) <= 1024
        && v.old
            .iter()
            .chain(&v.new)
            .all(|u| u.body.encode_utf16().count() <= MAX_DENSE_BODY)
    {
        return true;
    }
    // The full Rust feature matrix also handles two-sided legal changes.
    // Bound the new dense path separately to avoid quadratic long-body work.
    n <= 64
        && m <= 64
        && n.saturating_mul(m) <= 4096
        && v.old
            .iter()
            .chain(&v.new)
            .all(|u| u.title.encode_utf16().count() <= 128 && u.body.encode_utf16().count() <= 128)
}

fn within_bounds(v: &Input) -> bool {
    v.old.len() <= MAX_SPARSE_UNITS
        && v.new.len() <= MAX_SPARSE_UNITS
        && v.old.iter().chain(&v.new).all(|u| {
            u.title.encode_utf16().count() <= 256
                && u.body.encode_utf16().count() <= MAX_SPARSE_BODY
                && u.header.encode_utf16().count() <= 512
                && u.number.len() <= 120
                && u.kind.len() <= 32
        })
}

#[cfg(test)]
fn validate(v: &Input) -> bool {
    try_match_raw(v).is_some()
}

#[cfg(test)]
fn match_raw(v: &Input) -> doc_unit_lineage::Result {
    try_match_raw(v).expect("supported raw legal lineage")
}

pub(crate) fn try_match_raw(v: &Input) -> Option<doc_unit_lineage::Result> {
    if !within_bounds(v) {
        return None;
    }
    if dense_budget(v) {
        Some(match_dense(v))
    } else {
        large_exact_reorder(v)
    }
}

pub(crate) fn convert(s: &str, mode: &str) -> String {
    doc_normalize::convert(&doc_normalize::Input {
        text: s.into(),
        mode: mode.into(),
    })
    .text
}
fn score_indel(a: &str, b: &str) -> f64 {
    let aa: Vec<u16> = a.encode_utf16().collect();
    let bb: Vec<u16> = b.encode_utf16().collect();
    if aa == bb {
        return 1.0;
    }
    if aa.is_empty() || bb.is_empty() {
        return 0.0;
    }
    let mut prev = vec![0usize; bb.len() + 1];
    let mut row = vec![0usize; bb.len() + 1];
    for x in &aa {
        for (j, y) in bb.iter().enumerate() {
            row[j + 1] = if x == y {
                prev[j] + 1
            } else {
                row[j].max(prev[j + 1])
            };
        }
        std::mem::swap(&mut prev, &mut row);
    }
    2.0 * prev[bb.len()] as f64 / (aa.len() + bb.len()) as f64
}
pub(crate) fn wordset(s: &str) -> HashSet<String> {
    WORD.find_iter(&s.to_lowercase())
        .map(|m| m.as_str().to_owned())
        .collect()
}
fn concepts(s: &str) -> HashSet<String> {
    CONCEPT
        .find_iter(&s.to_lowercase())
        .filter_map(|m| {
            let mut w = m.as_str().to_owned();
            if matches!(
                w.as_str(),
                "the"
                    | "a"
                    | "an"
                    | "of"
                    | "for"
                    | "to"
                    | "and"
                    | "or"
                    | "etc"
                    | "etcetera"
                    | "on"
                    | "in"
                    | "regarding"
                    | "concerning"
                    | "article"
                    | "section"
                    | "clause"
            ) {
                return None;
            }
            for (prefix, canonical) in [
                ("provid", "provide"),
                ("provis", "provide"),
                ("inform", "information"),
                ("operat", "operation"),
                ("policy", "operation"),
                ("protect", "privacy"),
                ("privacy", "privacy"),
                ("person", "privacy"),
                ("obligat", "obligation"),
                ("duti", "obligation"),
                ("terminat", "termination"),
                ("cancel", "termination"),
                ("compensat", "damages"),
                ("damage", "damages"),
                ("confidenti", "confidentiality"),
                ("secret", "confidentiality"),
                ("use", "use"),
                ("usage", "use"),
                ("pay", "payment"),
                ("payment", "payment"),
                ("applic", "scope"),
                ("scope", "scope"),
                ("defin", "definition"),
                ("meaning", "definition"),
                ("amend", "amendment"),
                ("revis", "amendment"),
                ("modif", "amendment"),
                ("chang", "amendment"),
                ("company", "company"),
                ("corporat", "company"),
                ("member", "user"),
                ("user", "user"),
            ] {
                if w.starts_with(prefix) {
                    w = canonical.into();
                    break;
                }
            }
            for suffix in ["관련", "관하여", "관한", "사항", "등"] {
                if w.ends_with(suffix) {
                    w.truncate(w.len() - suffix.len());
                    break;
                }
            }
            if w.is_empty() { None } else { Some(w) }
        })
        .collect()
}
fn overlap(a: &HashSet<String>, b: &HashSet<String>) -> (usize, f64, f64) {
    let shared = a.intersection(b).count();
    let jac = shared as f64 / a.union(b).count().max(1) as f64;
    let contain = shared as f64 / a.len().min(b.len()).max(1) as f64;
    (shared, jac, contain)
}
pub(crate) fn title_sim(a: &RawUnit, b: &RawUnit) -> f64 {
    let raw = score_indel(&convert(&a.title, "lineage"), &convert(&b.title, "lineage"));
    let ca = concepts(&a.title);
    let cb = concepts(&b.title);
    if ca.is_empty() || cb.is_empty() {
        return raw;
    }
    let (_, jac, contain) = overlap(&ca, &cb);
    raw.max(jac.max(0.94 * contain))
}
pub(crate) fn body_sim(a: &RawUnit, b: &RawUnit) -> f64 {
    let x = convert(&a.body, "lineage");
    let y = convert(&b.body, "lineage");
    if !x.is_empty() && x == y {
        return 1.0;
    }
    let seq = score_indel(&x, &y);
    let aa = wordset(&a.body);
    let bb = wordset(&b.body);
    if aa.is_empty() || bb.is_empty() {
        return seq;
    }
    let (_, jac, contain) = overlap(&aa, &bb);
    seq.max((0.88 * contain).max(0.82 * jac))
}
fn structure_signature(s: &str) -> [usize; 3] {
    [
        s.chars().filter(|c| ('①'..='⑳').contains(c)).count(),
        NUMERIC.find_iter(s).count(),
        KOREAN.find_iter(s).count(),
    ]
}
fn structure_sim(a: &str, b: &str) -> f64 {
    let x = structure_signature(a);
    let y = structure_signature(b);
    let diff = x.iter().zip(y).map(|(a, b)| a.abs_diff(b)).sum::<usize>();
    let den = x.iter().sum::<usize>() + y.iter().sum::<usize>();
    (1.0 - diff as f64 / den.max(1) as f64).max(0.0)
}
pub(crate) fn lineage_sim(a: &RawUnit, b: &RawUnit, title: f64, body: f64) -> f64 {
    let st = structure_sim(&a.body, &b.body);
    let titles = !a.title.is_empty() && !b.title.is_empty();
    let mut score = if titles {
        0.54 * title + 0.40 * body + 0.06 * st
    } else {
        0.90 * body + 0.10 * st
    };
    if !a.number.is_empty() && a.number.eq_ignore_ascii_case(&b.number) {
        score += 0.015;
    }
    if title >= 0.88 || body >= 0.88 {
        score = score.max(0.84);
    }
    if title >= 0.72 && body >= 0.35 {
        score = score.max(0.74);
    }
    score.min(1.0)
}
fn generic_sim(a: &str, b: &str) -> f64 {
    let x = convert(a, "normalize");
    let y = convert(b, "normalize");
    if x == y {
        return 1.0;
    }
    if x.is_empty() || y.is_empty() {
        return 0.0;
    }
    let a = TOKEN.find_iter(&x).map(|x| x.as_str()).collect::<Vec<_>>();
    let b = TOKEN.find_iter(&y).map(|x| x.as_str()).collect::<Vec<_>>();
    let mut prev = vec![0usize; b.len() + 1];
    let mut row = vec![0usize; b.len() + 1];
    for v in &a {
        for (j, z) in b.iter().enumerate() {
            row[j + 1] = if v == z {
                prev[j] + 1
            } else {
                row[j].max(prev[j + 1])
            };
        }
        std::mem::swap(&mut prev, &mut row);
    }
    2.0 * prev[b.len()] as f64 / (a.len() + b.len()).max(1) as f64
}
pub(crate) fn low_information(s: &str) -> bool {
    matches!(
        convert(s, "lineage").as_str(),
        "general"
            | "generalprovisions"
            | "other"
            | "others"
            | "miscellaneous"
            | "miscellaneousprovisions"
            | "provisions"
            | "supplementaryprovisions"
            | "etc"
            | "기타"
            | "기타사항"
            | "일반"
            | "일반사항"
            | "총칙"
            | "부칙"
    )
}
// Match a sparse one-sided insertion/deletion, unchanged permutation, or
// changed article body by its unique exact title. This is a strict subset of
// the C# strong-title-anchor rule: every surviving title has score 1.0.
// Unmatched articles can occur on only one side, so the managed residual and
// DP passes cannot create further matches. Ambiguous lexical concepts are
// rejected because different titles can otherwise also score 1.0.
fn large_exact_reorder(v: &Input) -> Option<doc_unit_lineage::Result> {
    let n = v.old.len();
    let m = v.new.len();
    if n == 0 || m == 0 {
        return None;
    }
    let mut concept_keys = HashMap::<Vec<String>, String>::new();
    for unit in v.old.iter().chain(&v.new) {
        if unit.kind != "article"
            || unit.title.is_empty()
            || !unit.number.is_ascii()
            || low_information(&unit.title)
        {
            return None;
        }
        let key = convert(&unit.title, "lineage");
        if key.is_empty() {
            return None;
        }
        let mut concept = concepts(&unit.title).into_iter().collect::<Vec<_>>();
        if !concept.is_empty() {
            concept.sort();
            match concept_keys.get(&concept) {
                Some(previous) if previous != &key => return None,
                Some(_) => {}
                None => {
                    concept_keys.insert(concept, key);
                }
            }
        }
    }
    let mut old_by_key = HashMap::with_capacity(n);
    for (i, unit) in v.old.iter().enumerate() {
        let key = convert(&unit.title, "lineage");
        if old_by_key.insert(key, i).is_some() {
            return None;
        }
    }
    let mut new_keys = HashSet::with_capacity(m);
    let mut matched = Vec::with_capacity(n.min(m));
    for (j, unit) in v.new.iter().enumerate() {
        let key = convert(&unit.title, "lineage");
        if !new_keys.insert(key.clone()) {
            return None;
        }
        if let Some(&i) = old_by_key.get(&key) {
            // The body can change. A unique, exact title still gives the
            // reference C# anchor a score of 1.0 independent of its body.
            if v.old[i].title != unit.title {
                return None;
            }
            matched.push((i, j));
        }
    }
    // On both-sided edits, the exact-title anchors remain authoritative only
    // when the small unmatched residue cannot be paired by the C# DP or move
    // pass. In particular, a shared number is not evidence on its own: a
    // low-similarity pair costs more than the two .48 gaps.
    if matched.len() != n.min(m) {
        let matched_old = matched.iter().map(|&(i, _)| i).collect::<HashSet<_>>();
        let matched_new = matched.iter().map(|&(_, j)| j).collect::<HashSet<_>>();
        let deleted = (0..n)
            .filter(|i| !matched_old.contains(i))
            .collect::<Vec<_>>();
        let inserted = (0..m)
            .filter(|j| !matched_new.contains(j))
            .collect::<Vec<_>>();
        if deleted.is_empty() || inserted.is_empty() || deleted.len() > 16 || inserted.len() > 16 {
            return None;
        }
        // Exact anchors never need body scoring. Keep the existing fuzzy
        // body-work bound for the uncommon, unmatched two-sided residue.
        if deleted
            .iter()
            .any(|&i| v.old[i].body.encode_utf16().count() > MAX_DENSE_BODY)
            || inserted
                .iter()
                .any(|&j| v.new[j].body.encode_utf16().count() > MAX_DENSE_BODY)
        {
            return None;
        }
        for &i in &deleted {
            for &j in &inserted {
                let title = title_sim(&v.old[i], &v.new[j]);
                let body = body_sim(&v.old[i], &v.new[j]);
                if title >= 0.35
                    || body >= 0.48
                    || lineage_sim(&v.old[i], &v.new[j], title, body) >= 0.43
                {
                    return None;
                }
            }
        }
    }
    matched.sort_unstable_by_key(|pair| pair.0);
    let moved = inversion_members(&matched, n);
    let matches = matched
        .into_iter()
        .map(|(i, j)| doc_unit_lineage::Match {
            base: i,
            other: j,
            score: 1.0,
            mode: if moved[i] || !v.old[i].number.eq_ignore_ascii_case(&v.new[j].number) {
                "moved".into()
            } else {
                "same".into()
            },
        })
        .collect();
    Some(doc_unit_lineage::Result { matches })
}

// A pair participates in a reversal iff a greater destination appeared
// before it or a smaller one appears later. This is exactly the union of
// pairwise inversions, with two linear scans instead of a dense loop.
pub(crate) fn inversion_members(pairs: &[(usize, usize)], n: usize) -> Vec<bool> {
    let mut moved = vec![false; n];
    let mut preceding_max = 0;
    for &(old, new) in pairs {
        moved[old] = preceding_max > new;
        preceding_max = preceding_max.max(new);
    }
    let mut following_min = usize::MAX;
    for &(old, new) in pairs.iter().rev() {
        moved[old] |= following_min < new;
        following_min = following_min.min(new);
    }
    moved
}

fn match_dense(v: &Input) -> doc_unit_lineage::Result {
    let to_unit = |u: &RawUnit| doc_unit_lineage::Unit {
        article: u.kind == "article",
        number: u.number.clone(),
        title: u.title.clone(),
        title_key: convert(&u.title, "lineage"),
        body_key: convert(&u.body, "lineage"),
        low_information_title: low_information(&u.title),
    };
    let old = v.old.iter().map(to_unit).collect();
    let new = v.new.iter().map(to_unit).collect();
    let features = v
        .old
        .iter()
        .flat_map(|a| {
            v.new.iter().map(move |b| {
                let article = a.kind == "article" && b.kind == "article";
                let (title, body, lineage) = if article {
                    let t = title_sim(a, b);
                    let c = body_sim(a, b);
                    (t, c, lineage_sim(a, b, t, c))
                } else {
                    (0.0, 0.0, 0.0)
                };
                let (non_article_score, non_article_threshold) =
                    if !article && a.kind != "article" && b.kind != "article" && a.kind == b.kind {
                        let text = |u: &RawUnit| {
                            if u.header.is_empty() {
                                u.body.clone()
                            } else if u.body.is_empty() {
                                u.header.clone()
                            } else {
                                format!("{}\n{}", u.header, u.body)
                            }
                        };
                        let mut score = generic_sim(&text(a), &text(b));
                        let mut threshold = 0.48;
                        if a.kind == "section" {
                            if a.number.eq_ignore_ascii_case(&b.number) {
                                score = score.max(0.88);
                                threshold = 0.30;
                            } else if !a.title.is_empty() && !b.title.is_empty() {
                                score = score.max(0.70 * generic_sim(&a.title, &b.title));
                            }
                        }
                        (score, threshold)
                    } else {
                        (0.0, 2.0)
                    };
                doc_unit_lineage::Feature {
                    title,
                    body,
                    lineage,
                    non_article_score,
                    non_article_threshold,
                }
            })
        })
        .collect();
    doc_unit_lineage::match_units(&doc_unit_lineage::Input { old, new, features })
}
#[cfg(test)]
mod tests {
    use super::*;
    fn u(n: &str, t: &str, b: &str) -> RawUnit {
        RawUnit {
            kind: "article".into(),
            number: n.into(),
            title: t.into(),
            header: format!("Article {n} ({t})"),
            body: b.into(),
        }
    }
    fn titled(i: usize) -> RawUnit {
        let letters = [
            (b'a' + ((i / (26 * 26)) % 26) as u8) as char,
            (b'a' + ((i / 26) % 26) as u8) as char,
            (b'a' + (i % 26) as u8) as char,
        ];
        let label = letters.iter().collect::<String>();
        u(
            &(i + 1).to_string(),
            &format!("Topic {label}"),
            &format!("Clause {i} applies"),
        )
    }

    #[test]
    fn large_sparse_article_reorder_handles_long_bodies_without_dense_work() {
        let mut old: Vec<_> = (0..1_100).map(titled).collect();
        old[25].body = "문".repeat(800);
        let mut new = old.clone();
        // A local inversion must flag both involved articles but not the
        // many unchanged neighbours before/after them.
        new.swap(512, 1_023);
        new[25].body.push_str(" revised");
        let matches = try_match_raw(&Input { old, new }).unwrap().matches;
        assert_eq!(matches.len(), 1_100);
        assert_eq!(matches[512].other, 1_023);
        assert_eq!(matches[1023].other, 512);
        assert_eq!(matches[25].mode, "same");
        // All indices crossed by either swapped article take part in an
        // inversion, not just the two extreme indices.
        for (i, found) in matches.iter().enumerate() {
            assert_eq!(
                found.mode,
                if (512..=1_023).contains(&i) {
                    "moved"
                } else {
                    "same"
                }
            );
        }
    }

    #[test]
    fn linear_inversion_marks_agree_with_pairwise_reference() {
        fn permute(order: &mut [usize], i: usize) {
            if i == order.len() {
                let pairs: Vec<_> = order.iter().enumerate().map(|(k, &v)| (2 * k, v)).collect();
                let mut expected = vec![false; order.len() * 2];
                for (i, &(a, x)) in pairs.iter().enumerate() {
                    for &(b, y) in &pairs[i + 1..] {
                        if x > y {
                            expected[a] = true;
                            expected[b] = true;
                        }
                    }
                }
                assert_eq!(inversion_members(&pairs, expected.len()), expected);
                return;
            }
            for j in i..order.len() {
                order.swap(i, j);
                permute(order, i + 1);
                order.swap(i, j);
            }
        }
        permute(&mut [0, 1, 2, 3, 4, 5], 0);
    }

    #[test]
    fn large_article_permutation_preserves_exact_moved_lineage() {
        let old: Vec<_> = (0..96).map(titled).collect();
        let new: Vec<_> = old
            .iter()
            .rev()
            .map(|unit| RawUnit {
                kind: unit.kind.clone(),
                number: unit.number.clone(),
                title: unit.title.clone(),
                header: unit.header.clone(),
                body: unit.body.clone(),
            })
            .collect();
        let input = Input { old, new };
        assert!(validate(&input));
        let result = match_raw(&input);
        assert_eq!(result.matches.len(), 96);
        assert!(
            result
                .matches
                .iter()
                .enumerate()
                .all(|(i, pair)| pair.base == i
                    && pair.other == 95 - i
                    && pair.score == 1.0
                    && pair.mode == "moved")
        );
    }

    #[test]
    fn large_article_changed_bodies_preserve_title_anchor() {
        let old: Vec<_> = (0..96).map(titled).collect();
        let mut new = old.clone();
        new[55].body.push_str(" revised");
        new[26].body = "개인정보 동의 없이".into();
        let input = Input { old, new };
        assert!(validate(&input));
        let result = match_raw(&input);
        assert_eq!(result.matches.len(), 96);
        assert!(
            result
                .matches
                .iter()
                .enumerate()
                .all(|(i, pair)| pair.base == i
                    && pair.other == i
                    && pair.score == 1.0
                    && pair.mode == "same")
        );
    }

    #[test]
    fn large_article_insertions_and_deletions_use_native_sparse_lineage() {
        let old: Vec<_> = (0..96).map(titled).collect();
        let mut inserted = old.clone();
        inserted.insert(48, titled(150));
        inserted[54].body.push_str(" revised");
        let input = Input {
            old: old.clone(),
            new: inserted,
        };
        assert!(validate(&input));
        let result = match_raw(&input);
        assert_eq!(result.matches.len(), 96);
        assert!(
            result
                .matches
                .iter()
                .enumerate()
                .all(|(i, pair)| { pair.base == i && pair.other == i + usize::from(i >= 48) })
        );

        let mut deleted = old.clone();
        deleted.remove(48);
        let input = Input { old, new: deleted };
        assert!(validate(&input));
        let result = match_raw(&input);
        assert_eq!(result.matches.len(), 95);
        assert!(result.matches.iter().all(|pair| {
            pair.base != 48 && pair.other == pair.base - usize::from(pair.base > 48)
        }));
    }

    #[test]
    fn large_article_disjoint_bidirectional_replacement_uses_sparse_rust() {
        let old: Vec<_> = (0..96).map(titled).collect();
        let mut new = old.clone();
        new[33] = u(
            "34",
            "Obsidian xylophone",
            "Pulsar nebula calcium heliosphere",
        );
        new[22].body.push_str(" amended");
        let input = Input { old, new };
        assert!(validate(&input));
        let matches = match_raw(&input).matches;
        assert_eq!(matches.len(), 95);
        assert!(
            matches.iter().all(|m| {
                m.base != 33 && m.other == m.base && m.score == 1.0 && m.mode == "same"
            })
        );
    }

    // Sixteen disjoint replacements in a 96-article document are proved
    // unmatched by the original C# DP and residual move decisions.
    #[test]
    fn large_article_sixteen_disjoint_replacements_use_sparse_rust() {
        let old: Vec<_> = (0..96).map(titled).collect();
        let mut new = old.clone();
        for k in 0..16 {
            let i = 2 + 5 * k;
            let suffix = format!(
                "zzz{}{}",
                (b'a' + (k / 26) as u8) as char,
                (b'a' + (k % 26) as u8) as char
            );
            new[i] = u(
                &(i + 1).to_string(),
                &format!("Obsidian Xylophone {suffix}"),
                "Pulsar nebula calcium heliosphere",
            );
        }
        let input = Input { old, new };
        assert!(validate(&input));
        let matches = match_raw(&input).matches;
        assert_eq!(matches.len(), 80);
        let expected = (0..96)
            .filter(|i| !(0..16).any(|k| *i == 2 + 5 * k))
            .collect::<Vec<_>>();
        assert_eq!(matches.iter().map(|m| m.base).collect::<Vec<_>>(), expected);
        assert!(
            matches
                .iter()
                .all(|m| m.base == m.other && m.score == 1.0 && m.mode == "same")
        );
    }

    #[test]
    fn large_article_seventeen_disjoint_replacements_remain_guarded() {
        let old: Vec<_> = (0..96).map(titled).collect();
        let mut new = old.clone();
        for k in 0..17 {
            let i = 2 + 5 * k;
            new[i] = u(
                &(i + 1).to_string(),
                &format!(
                    "Obsidian Xylophone zzz{}{}",
                    (b'a' + (k / 26) as u8) as char,
                    (b'a' + (k % 26) as u8) as char
                ),
                "Pulsar nebula calcium heliosphere",
            );
        }
        assert!(!validate(&Input { old, new }));
    }

    #[test]
    fn large_article_similar_bidirectional_replacement_stays_on_fallback() {
        let old: Vec<_> = (0..96).map(titled).collect();
        let mut new = old.clone();
        new[33] = u("34", "Topic aaf", "Clause 33 applies");
        assert!(!validate(&Input { old, new }));
    }

    #[test]
    fn large_article_two_sided_replacements_or_ambiguous_titles_reject_sparse_path() {
        let old: Vec<_> = (0..96).map(titled).collect();
        let mut changed = old.clone();
        changed[12].title = "Topic aaa".into();
        assert!(!validate(&Input {
            old: old.clone(),
            new: changed,
        }));
        let mut replaced = old.clone();
        replaced[20] = titled(200);
        assert!(!validate(&Input { old, new: replaced }));
    }

    #[test]
    fn dense_large_legal_unit_matching_handles_two_sided_replacements() {
        let old: Vec<_> = (0..60).map(titled).collect();
        let mut new = old.clone();
        new[12] = titled(160);
        new[41] = titled(161);
        new[25].body.push_str(" Revised obligations apply.");
        let request = Input { old, new };
        assert!(dense_budget(&request));
        assert!(validate(&request));
        let matched = match_raw(&request);
        assert!(matched.matches.len() >= 58);
        assert!(
            matched
                .matches
                .iter()
                .any(|m| { m.base == 25 && m.other == 25 && m.mode == "same" })
        );
    }

    #[test]
    fn dense_large_legal_unit_matching_rejects_oversize_two_sided_changes() {
        let old: Vec<_> = (0..65).map(titled).collect();
        let mut new = old.clone();
        new[12] = titled(160);
        new[41] = titled(161);
        let request = Input { old, new };
        assert!(!dense_budget(&request));
        assert!(!validate(&request));
    }

    #[test]
    fn direct_raw_lineage_follows_moved_article() {
        let v = Input {
            old: vec![
                u("8", "Privacy", "Personal data handling."),
                u("7", "Payments", "Payments shall be processed."),
            ],
            new: vec![
                u("7", "Privacy", "Personal data handling."),
                u("8", "Payments", "Payments shall be processed."),
            ],
        };
        let result = match_raw(&v);
        assert_eq!(result.matches.len(), 2);
        assert_eq!(result.matches[0].other, 0);
        assert_eq!(result.matches[1].other, 1);
    }
}
