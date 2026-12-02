//! SGV 使用同一个 liblzma 单线程编码器流式处理整个 TAR。托管端拥有输入输出缓冲和文件。
use liblzma::stream::{
    Action, Check, Error, Filters, LzmaOptions, MatchFinder, Status, Stream, PRESET_EXTREME,
};
use std::slice;

/// 初始化不分块的 LZMA2/CRC64 编码器或有内存上限的 XZ 解码器。
#[no_mangle]
pub unsafe extern "C" fn kg_sgv_xz_create(
    encode: i32,
    dictionary: u32,
    nice: u32,
    depth: u32,
    handle: *mut *mut Stream,
) -> i32 {
    let make = || -> Result<Stream, Error> {
        if encode == 0 {
            // 移动端和桌面共用 96 MiB 解码预算（含字典及解码器开销）。
            return Stream::new_stream_decoder(96 << 20, 0);
        }
        let mut options = LzmaOptions::new_preset(9 | PRESET_EXTREME)?;
        options
            .dict_size(dictionary)
            .match_finder(MatchFinder::BinaryTree4);
        if nice != 0 {
            options.nice_len(nice);
        }
        if depth != 0 {
            options.depth(depth);
        }
        let mut filters = Filters::new();
        filters.lzma2(&options);
        Stream::new_stream_encoder(&filters, Check::Crc64)
    };
    match make() {
        Ok(stream) => {
            *handle = Box::into_raw(Box::new(stream));
            0
        }
        Err(err) => error(err),
    }
}

fn error(err: Error) -> i32 {
    match err {
        Error::Mem => -2,
        Error::MemLimit => -3,
        _ => -1,
    }
}

/// 一次调用最多处理托管端交付的缓冲区；返回值 1 表示已完成尾部校验或写入。
#[no_mangle]
pub unsafe extern "C" fn kg_sgv_xz_process(
    handle: &mut Stream,
    input: *const u8,
    in_size: usize,
    output: *mut u8,
    out_size: usize,
    finish: i32,
    consumed: &mut usize,
    produced: &mut usize,
) -> i32 {
    let input = if in_size == 0 {
        &[]
    } else {
        slice::from_raw_parts(input, in_size)
    };
    let output = slice::from_raw_parts_mut(output, out_size);
    let (before_in, before_out) = (handle.total_in(), handle.total_out());
    let result = handle.process(
        input,
        output,
        if finish != 0 {
            Action::Finish
        } else {
            Action::Run
        },
    );
    *consumed = (handle.total_in() - before_in) as usize;
    *produced = (handle.total_out() - before_out) as usize;
    match result {
        Ok(Status::StreamEnd) => 1,
        Ok(Status::MemNeeded) => -1,
        Ok(_) => 0,
        Err(err) => error(err),
    }
}

/// 释放流和字典，取消写入时不会强制压完剩余数据。
#[no_mangle]
pub unsafe extern "C" fn kg_sgv_xz_free(handle: *mut Stream) {
    if !handle.is_null() {
        drop(Box::from_raw(handle));
    }
}
