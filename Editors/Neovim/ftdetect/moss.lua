-- Choose the editor filetype before syntax is loaded; this does not select a compiler mode.
vim.filetype.add({
  extension = {
    moss = function(_, bufnr)
      local mode
      if bufnr and bufnr >= 0 and vim.api.nvim_buf_is_valid(bufnr) then
        mode = vim.b[bufnr].moss_mode
      end
      if mode == nil then
        mode = vim.g.moss_mode
      end
      if mode == nil or mode == 'typed' then
        return 'moss'
      end
      if mode == 'css' then
        return 'css'
      end
      vim.notify('Invalid moss_mode: expected "typed" or "css"; using "typed"', vim.log.levels.WARN)
      return 'moss'
    end,
  },
})
