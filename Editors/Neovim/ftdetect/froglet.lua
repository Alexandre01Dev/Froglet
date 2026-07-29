-- Froglet source and interface files.
vim.filetype.add({
  extension = {
    flet = "froglet",
    fleti = "froglet",
  },
  filename = {
    ["froglet.fletproj"] = "json",
  },
  pattern = {
    [".*%.frogproj"] = "json",
    [".*%.frogscene"] = "json",
    [".*%.frogview"] = "json",
  },
})
