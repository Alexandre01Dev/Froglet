-- The languages froglet-lsp serves (LILYFRAME_FLETX_MOSS_PLAN.md §4.4), for Neovim.
--
-- froglet.registry is generated from Editors/Languages: the filetypes the plugin knows and attaches the server to.
-- A workspace or a frog package may bring more (.froglet/languages, .frog/packages/<name>/languages); the server lists
-- them in its answer to `froglet/languages`. adopt() reads that answer and, for each analysed language the plugin does
-- not know: adds its file names to vim.filetype, attaches the running client to its buffers, and links its custom
-- semantic token types (@lsp.type.<id>) to the standard type they declare as superType. No plugin update needed.

local registry = require("froglet.registry")

local M = {}

--- The filetypes the server attaches to: the generated ones, then those adopt() added.
M.filetypes = vim.deepcopy(registry.lsp_filetypes)

local adopted = {}

-- Neovim 0.11 calls client methods with ":"; 0.10 with ".".
local function call(client, method, ...)
  if vim.fn.has("nvim-0.11") == 1 then
    return client[method](client, ...)
  end
  return client[method](...)
end

local function is_known(filetype)
  return vim.tbl_contains(registry.known_filetypes, filetype) or adopted[filetype] ~= nil
end

--- Links a token type to its superType's highlight, unless the user's colours already define it.
--- @param id string
--- @param super_type string
function M.link_token_type(id, super_type)
  local group = "@lsp.type." .. id
  local existing = vim.api.nvim_get_hl(0, { name = group })
  if next(existing) == nil then
    vim.api.nvim_set_hl(0, group, { link = "@lsp.type." .. super_type, default = true })
  end
end

for _, token_type in ipairs(registry.token_types) do
  M.link_token_type(token_type.id, token_type.super_type)
end

--- Lua pattern for a registry pattern (one `*`, no folder). Without a separator, vim.filetype matches it against the
--- file name alone, anchored at both ends.
local function lua_pattern(pattern)
  local star = pattern:find("*", 1, true)
  local escape = function(text)
    return (text:gsub("[%^%$%(%)%%%.%[%]%*%+%-%?]", "%%%0"))
  end
  return escape(pattern:sub(1, star - 1)) .. ".*" .. escape(pattern:sub(star + 1))
end

--- What a `froglet/languages` answer adds: the analysed languages the plugin does not know.
--- @param result table
--- @return table[] languages { filetype, extensions, filenames, patterns, token_types }
function M.extra_languages(result)
  local extras = {}
  local by_filetype = {}
  for _, entry in ipairs((result or {}).languages or {}) do
    local filetype = entry.editorLanguage
    if type(filetype) == "string" and entry.analyzer ~= "none" and filetype:match("^[%w_-]+$") and not is_known(filetype) then
      local extra = by_filetype[filetype]
      if not extra then
        extra = { filetype = filetype, extensions = {}, filenames = {}, patterns = {}, token_types = {} }
        by_filetype[filetype] = extra
        table.insert(extras, extra)
      end
      local match = entry.match or {}
      for _, extension in ipairs(match.extensions or {}) do
        table.insert(extra.extensions, (extension:gsub("^%.", "")))
      end
      for _, filename in ipairs(match.filenames or {}) do
        if not filename:find("[/\\]") then
          table.insert(extra.filenames, filename)
        end
      end
      for _, pattern in ipairs(match.patterns or {}) do
        if not pattern:find("[/\\]") and select(2, pattern:gsub("%*", "")) == 1 then
          table.insert(extra.patterns, pattern)
        end
      end
      for _, token_type in ipairs(entry.semanticTokenTypes or {}) do
        table.insert(extra.token_types, token_type)
      end
    end
  end
  -- A language left with no file name it may claim is not adopted.
  extras = vim.tbl_filter(function(extra)
    return #extra.extensions + #extra.filenames + #extra.patterns > 0
  end, extras)
  table.sort(extras, function(left, right)
    return left.filetype < right.filetype
  end)
  return extras
end

--- Applies one answer: filetypes, token colours, and the client attached to the buffers of the new filetypes.
--- @param result table the `froglet/languages` answer
--- @param client vim.lsp.Client|nil the running client, attached to the new filetypes' buffers
--- @return table[] the languages added
function M.apply(result, client)
  local extras = M.extra_languages(result)
  for _, extra in ipairs(extras) do
    adopted[extra.filetype] = extra
    table.insert(M.filetypes, extra.filetype)
    local spec = { extension = {}, filename = {}, pattern = {} }
    for _, extension in ipairs(extra.extensions) do
      spec.extension[extension] = extra.filetype
    end
    for _, filename in ipairs(extra.filenames) do
      spec.filename[filename] = extra.filetype
    end
    for _, pattern in ipairs(extra.patterns) do
      spec.pattern[lua_pattern(pattern)] = extra.filetype
    end
    vim.filetype.add(spec)
    for _, token_type in ipairs(extra.token_types) do
      M.link_token_type(token_type.id, token_type.superType)
    end
    if client then
      vim.api.nvim_create_autocmd("FileType", {
        group = vim.api.nvim_create_augroup("FrogletLanguage_" .. extra.filetype, { clear = true }),
        pattern = extra.filetype,
        callback = function(event)
          if not call(client, "is_stopped") then
            vim.lsp.buf_attach_client(event.buf, client.id)
          end
        end,
      })
    end
  end
  -- Buffers already open whose file the new rules now name.
  if #extras > 0 then
    for _, bufnr in ipairs(vim.api.nvim_list_bufs()) do
      if vim.api.nvim_buf_is_loaded(bufnr) and vim.bo[bufnr].filetype == "" and vim.api.nvim_buf_get_name(bufnr) ~= "" then
        local filetype = vim.filetype.match({ buf = bufnr })
        if filetype and adopted[filetype] then
          vim.bo[bufnr].filetype = filetype
        end
      end
    end
  end
  return extras
end

--- Has a client follow the open files of other languages that a program can name (physics.h, words.rs, page.html), under
--- its root: the server then reads what the buffer holds, saved or not. They keep their filetype and their own servers;
--- `frog lsp` answers nothing about them.
--- @param client vim.lsp.Client
function M.follow(client)
  local root = client.root_dir or (client.config or {}).root_dir
  if not root or #(registry.named_files or {}) == 0 then
    return
  end
  root = vim.fs.normalize(root)

  local function attach(bufnr)
    local path = vim.fs.normalize(vim.api.nvim_buf_get_name(bufnr))
    if vim.bo[bufnr].buftype == "" and path:sub(1, #root + 1) == root .. "/" and not vim.lsp.buf_is_attached(bufnr, client.id) then
      vim.lsp.buf_attach_client(bufnr, client.id)
    end
  end

  local patterns = vim.tbl_map(function(extension)
    return "*." .. extension
  end, registry.named_files)
  vim.api.nvim_create_autocmd({ "BufReadPost", "BufNewFile" }, {
    group = vim.api.nvim_create_augroup("FrogletNamedFiles_" .. client.id, { clear = true }),
    pattern = patterns,
    callback = function(event)
      if call(client, "is_stopped") then
        -- Removes this autocommand.
        return true
      end
      attach(event.buf)
    end,
  })
  for _, bufnr in ipairs(vim.api.nvim_list_bufs()) do
    local extension = vim.fn.fnamemodify(vim.api.nvim_buf_get_name(bufnr), ":e")
    if vim.api.nvim_buf_is_loaded(bufnr) and vim.tbl_contains(registry.named_files, extension) then
      attach(bufnr)
    end
  end
end

--- Asks a started client for its languages and applies the answer (on_init of the LSP configurations).
--- @param client vim.lsp.Client
function M.adopt(client)
  vim.schedule(function()
    M.follow(client)
  end)
  local experimental = ((client.server_capabilities or {}).experimental or {})
  if not experimental.frogletLanguages then
    return
  end
  call(client, "request", "froglet/languages", {}, function(err, result)
    if err or not result then
      return
    end
    vim.schedule(function()
      M.apply(result, client)
    end)
  end)
end

return M
