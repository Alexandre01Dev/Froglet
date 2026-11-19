" CSS is the baseline; typed MOSS blocks have a deliberately shallow overlay.
if exists('b:current_syntax')
  finish
endif
runtime! syntax/css.vim
unlet! b:current_syntax

" Recognize declaration shapes, not arbitrary CSS functions such as style().
syn region mossTyped start=/^\s*\ze\%(tokens\|breakpoints\)\s*{/ end=/}/ contains=mossDeclaration,mossProperty,mossToken,mossNumber,mossColor,mossLineComment,mossBlockComment,mossString,mossAtRule,mossState,mossNested
syn region mossTyped start=/^\s*\zestyle\s\+[A-Za-z_][A-Za-z0-9_.-]*\%([[:space:]]\+extends[[:space:]]\+[A-Za-z_][A-Za-z0-9_.-]*\)\?\s*{/ end=/}/ contains=mossDeclaration,mossStyleName,mossProperty,mossToken,mossNumber,mossColor,mossLineComment,mossBlockComment,mossString,mossAtRule,mossState,mossNested
syn region mossNested start=/\%(^\s*\%(tokens\|breakpoints\)\s*\|^\s*style\s\+[^{}]*\)\@<!{/ end=/}/ contained transparent contains=mossProperty,mossToken,mossNumber,mossColor,mossLineComment,mossBlockComment,mossString,mossAtRule,mossState,mossNested
syn match mossDeclaration /\<\%(tokens\|breakpoints\|style\)\>/ contained
syn match mossExtends /\<extends\>/ contained
syn match mossStyleName /\%(\<style\s\+\)\@<=[A-Za-z_][A-Za-z0-9_.-]*\%([[:space:]]\+extends[[:space:]]\+[A-Za-z_][A-Za-z0-9_.-]*\)\?/ contained contains=mossExtends
syn match mossLineComment /\%(^\|\s\)\zs\/\/.*$/
syn region mossBlockComment start=/\/\*/ end=/\*\//
syn region mossString start=/"/ skip=/\\./ end=/"/ contained
syn region mossString start=/'/ skip=/\\./ end=/'/ contained
syn match mossAtRule /@[A-Za-z_][A-Za-z0-9_-]*/ contained
syn match mossState /:[A-Za-z_][A-Za-z0-9_-]*\ze\s*{/ contained
syn match mossToken /\<[A-Za-z_][A-Za-z0-9_-]*\(\.[A-Za-z_][A-Za-z0-9_-]*\)\+\>/ contained
syn match mossProperty /[A-Za-z_][A-Za-z0-9_.-]*\ze\s*:/ contained
syn match mossNumber /\<\d\+\%(\.\d\+\)\?\%(px\|rem\|em\|vw\|vh\|ch\|fr\|ms\|s\|deg\|rad\|turn\|%\)\?/ contained
syn match mossColor /#[0-9A-Fa-f]\{3,8}\>/ contained

hi def link mossDeclaration Keyword
hi def link mossExtends Keyword
hi def link mossStyleName Type
hi def link mossLineComment Comment
hi def link mossBlockComment Comment
hi def link mossString String
hi def link mossAtRule PreProc
hi def link mossState Special
hi def link mossProperty Identifier
hi def link mossToken Identifier
hi def link mossNumber Number
hi def link mossColor Constant
let b:current_syntax = 'moss'
