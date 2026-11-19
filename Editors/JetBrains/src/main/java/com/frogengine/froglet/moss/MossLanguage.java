package com.frogengine.froglet.moss;

import com.intellij.lang.Language;

public final class MossLanguage extends Language {
    public static final MossLanguage INSTANCE = new MossLanguage();

    private MossLanguage() {
        super("MOSS");
    }
}
