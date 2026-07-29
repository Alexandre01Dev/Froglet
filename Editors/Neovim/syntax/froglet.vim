" Baseline Vim syntax for Froglet.
"
" Deliberately shallow. The server's semantic tokens are what tell a parameter from a field
" from a class, and they arrive as soon as it attaches. This file exists for the moment before
" that — a file opened with no server, or while it starts — so the buffer is never raw white.

if exists("b:current_syntax")
  finish
endif

syn keyword frogletKeyword var const ref if else while for in is break continue
syn keyword frogletKeyword defer using try catch finally throw fun return
syn keyword frogletKeyword on event emit import include use as exclude export
syn keyword frogletKeyword abstract static override class struct interface extends init
syn keyword frogletKeyword private readonly this super
syn keyword frogletBoolean true false
syn keyword frogletNull null

syn match   frogletNumber "\<\d\+\(\.\d\+\)\?\>"
syn region  frogletString start=+"+ skip=+\\.+ end=+"+ contains=frogletEscape
syn match   frogletEscape "\\." contained
syn match   frogletComment "//.*$" contains=frogletTodo
syn region  frogletComment start="/\*" end="\*/" contains=frogletTodo
syn keyword frogletTodo TODO FIXME NOTE XXX contained
syn match   frogletAnnotation "@\w\+"

hi def link frogletKeyword    Keyword
hi def link frogletBoolean    Boolean
hi def link frogletNull       Constant
hi def link frogletNumber     Number
hi def link frogletString     String
hi def link frogletEscape     SpecialChar
hi def link frogletComment    Comment
hi def link frogletTodo       Todo
hi def link frogletAnnotation PreProc

let b:current_syntax = "froglet"
