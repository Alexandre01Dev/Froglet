-- Buffer-local settings for Froglet files.
--
-- Indentation is not opinionated here: FROGLET_SPEC.md defines no canonical style, which is
-- also why the server offers no formatter. Four spaces matches the repository's own examples.
vim.bo.commentstring = "// %s"
vim.bo.comments = "s1:/*,mb:*,ex:*/,://"
vim.bo.expandtab = true
vim.bo.shiftwidth = 4
vim.bo.softtabstop = 4
