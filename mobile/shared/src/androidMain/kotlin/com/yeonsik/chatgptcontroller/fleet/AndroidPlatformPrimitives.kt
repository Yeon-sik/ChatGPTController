package com.yeonsik.chatgptcontroller.fleet

import java.util.UUID

public actual fun newStableProfileId(): String = UUID.randomUUID().toString()

public actual fun currentUnixSeconds(): Long =
    System.currentTimeMillis() / 1_000L
