package com.yeonsik.chatgptcontroller.fleet

/** Platform-neutral stable local profile identifier. */
public expect fun newStableProfileId(): String

/** Unix time used only for local timestamps and stale/countdown presentation. */
public expect fun currentUnixSeconds(): Long
