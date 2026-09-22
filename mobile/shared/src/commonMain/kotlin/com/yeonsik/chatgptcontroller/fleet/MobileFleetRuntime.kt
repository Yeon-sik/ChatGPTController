package com.yeonsik.chatgptcontroller.fleet

/** Stable host-facing factory for Swift/Obj-C clients of the KMP framework. */
public object MobileFleetRuntime {
    public fun createCoordinator(context: Any? = null): MobileFleetCoordinator =
        MobileFleetCoordinator(platformFleetSecureStateStore(context))
}
