package com.frogengine.froglet.project;

import com.intellij.lang.Language;

public final class FrogletProjectLanguage extends Language {
    public static final FrogletProjectLanguage INSTANCE = new FrogletProjectLanguage();

    private FrogletProjectLanguage() {
        super("FrogletProject");
    }
}
