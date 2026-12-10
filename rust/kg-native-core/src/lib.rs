// KuroakiGimmick host extension crate: audio decoding and SGV XZ compression/decompression.
// All shared chart parsing, note motion, BPM, timeline snapshots, and memory limits live in kenoma-native.
#![allow(clippy::missing_safety_doc)]

mod audio;
mod project_xz;
