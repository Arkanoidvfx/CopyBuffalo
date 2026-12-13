# CJK reading tables

The Symbols tab finds kanji, hanzi and hangul by the Latin letters that spell their reading (`ki` → き, 木) and shows reading and meaning on hover. Kana and hangul are composed by rule in `Cjk.cs`; Han characters come from the tables here.

Everything in this folder is written by `tools/Bake-Cjk.ps1`. Do not edit the tables by hand: rerun the script.

| File | Source | Licence |
|---|---|---|
| `kanji.tsv` | [KANJIDIC2](https://www.edrdg.org/wiki/index.php/KANJIDIC_Project) `2026-347`, `http://www.edrdg.org/kanjidic/kanjidic2.xml.gz`, fetched 2026-12-13 | CC BY-SA 4.0, `KANJIDIC2-CC-BY-SA-4.0.txt` |
| `hanzi.tsv`, `frequent.txt` | Unicode Han Database `18.0.0`, `https://www.unicode.org/Public/18.0.0/ucd/Unihan.zip` | Unicode License V3, `Unicode-License-V3.txt` |

SHA-256 of the downloads this bake was made from:

- `Unihan.zip` `4C93EA9C1F636451729A840978F1667A53886AF37BA854FDCCE109721C63D43E`
- `kanjidic2.xml.gz` `7EF5AC1F5705728AE94641C742FED2211514E54A2C6920D76F62F4DDE3045190`

`Unihan.zip` is versioned and stays the same; KANJIDIC2 is rebuilt daily, so a new bake changes its hash and version.

## What is in the tables

- `kanji.tsv`, 3125 rows: every kanji with a school grade or a newspaper frequency rank (jōyō, jinmeiyō and the ranked rest). On readings in katakana, kun readings in hiragana with a dot where okurigana begins, English meanings. Rows are ordered by frequency rank, then grade, then stroke count.
- `hanzi.tsv`, 5600 rows: the 3500 most common simplified characters (`kTGH`), their traditional forms, Hong Kong school characters (`kGradeLevel`), and the kanji of `kanji.tsv` that Chinese does not use (form `J`: shown in a tooltip, never offered as Chinese). Pinyin with tones, Korean reading, English meaning. Rows are ordered by corpus count (`kHanyuPinlu`); a traditional form follows its simplified one.
- `frequent.txt`: the 100 most frequent hanzi, simplified on line 1 and traditional on line 2. This is the static "Chinese" group.

Row order is search order, so the app never sorts. The tables are embedded resources, loaded on the first search or tooltip that needs them. KANJIDIC2 data stays in its own file under its own licence; the app itself is MIT. Both licence texts are copied to `licenses/` in a distribution.
