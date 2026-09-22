package com.yeonsik.chatgptcontroller.fleet

import kotlinx.cinterop.ExperimentalForeignApi
import platform.Foundation.NSUUID
import platform.posix.time

public actual fun newStableProfileId(): String = NSUUID.UUID().UUIDString

@OptIn(ExperimentalForeignApi::class)
public actual fun currentUnixSeconds(): Long =
    time(null)