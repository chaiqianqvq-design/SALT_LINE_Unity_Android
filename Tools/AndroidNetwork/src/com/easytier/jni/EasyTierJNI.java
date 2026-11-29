package com.easytier.jni;

public final class EasyTierJNI {
    static { System.loadLibrary("easytier_android_jni"); }
    private EasyTierJNI() {}
    public static native int parseConfig(String config);
    public static native int runNetworkInstance(String config);
    public static native int setTunFd(String instanceName, int fd);
    public static native int deleteNetworkInstance(String instanceName);
}
