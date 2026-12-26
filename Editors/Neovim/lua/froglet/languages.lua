-- The languages froglet-lsp serves (LILYFRAME_FLETX_MOSS_PLAN.md §4.4), for Neovim.
--
-- froglet.registry is generated from Editors/Languages: the filetypes the plugin knows and attaches the server to.
-- A workspace or a frog package may bring more (.froglet/languages, .frog/packages/<name>/languages); the server lists
-- them in its answer to `froglet/languages`. adopt() reads that answer and, for each analysed language the plugin does
-- not know: adds its file names to vim.filetype, attaches the running client to its buffers, and links its custom
-- semantic token types (@lsp.type.<id>) to the standard type they declare as superType. No plugin update needed.

local registry = require("froglet.registry")
local patterns = require("froglet.language_patterns")

local M = {}

--- The filetypes the server attaches to: the generated ones, then those adopt() added.
M.filetypes = vim.deepcopy(registry.lsp_filetypes)

local adopted = {}
local projects = {}
local detecting = false

-- Neovim 0.11 calls client methods with ":"; 0.10 with ".".
local function call(client, method, ...)
  if vim.fn.has("nvim-0.11") == 1 then
    return client[method](client, ...)
  end
  return client[method](...)
end

-- The nearest live client owns a path, even if it has no rule for that particular file.
local function project_language(path)
  local owner, relative, depth = nil, nil, -1
  for root, project in pairs(projects) do
    local name = patterns.relative(root, path)
    if name and #root > depth and not call(project.client, "is_stopped") then
      owner, relative, depth = project, name, #root
    end
  end
  if not owner then return end
  local filetype = patterns.lookup(owner.selectors, relative)
  if filetype then
    -- A nested project can exist before its first client starts.
    local marker = vim.fs.find({ "project.pad", "froglet.fletproj" }, {
      path = vim.fs.dirname(path), upward = true, type = "file", stop = owner.root,
    })[1]
    if marker and vim.fs.dirname(marker) ~= owner.root then return end
  end
  return filetype, owner.client
end

local function register_project(root, client, selectors)
  for folder, project in pairs(projects) do
    if call(project.client, "is_stopped") then projects[folder] = nil end
  end
  root = vim.fs.normalize(root)
  projects[root] = { root = root, client = client, selectors = selectors }
  if detecting or not next(selectors) then return end
  -- Neovim passes the full path to patterns containing a slash. Match before extension defaults.
  local function detect(path)
    local filetype = project_language(path)
    return filetype
  end
  vim.filetype.add({ pattern = { [".*/.*"] = { detect, { priority = 100 } } } })
  detecting = true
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
--- @return table[] languages { filetype, extensions, filenames, patterns, project_patterns, token_types }
function M.extra_languages(result)
  local extras = {}
  local by_filetype = {}
  for _, entry in ipairs((result or {}).languages or {}) do
    local filetype = entry.editorLanguage
    if type(filetype) == "string" and entry.analyzer ~= "none" and filetype:match("^[%w_-]+$")
        and not vim.tbl_contains(registry.known_filetypes, filetype) then
      local extra = by_filetype[filetype]
      if not extra then
        extra = { filetype = filetype, extensions = {}, filenames = {}, patterns = {}, project_patterns = {}, token_types = {} }
        by_filetype[filetype] = extra
        table.insert(extras, extra)
      end
      local match = entry.match or {}
      local function project_pattern(pattern)
        local selector = patterns.selector(pattern)
        if selector then table.insert(extra.project_patterns, selector) end
      end
      for _, extension in ipairs(match.extensions or {}) do
        if patterns.literal(extension) and extension:sub(1, 1) == "." then
          if entry.analyzer == "workbench" then
            project_pattern("*" .. extension)
          else
            table.insert(extra.extensions, extension:sub(2))
          end
        end
      end
      for _, filename in ipairs(match.filenames or {}) do
        if patterns.literal(filename) then
          table.insert(extra.filenames, filename)
        end
      end
      for _, pattern in ipairs(match.patterns or {}) do
        if entry.analyzer ~= "workbench" and type(pattern) == "string" and select(2, pattern:gsub("%*", "")) == 1
            and patterns.literal((pattern:gsub("%*", ""))) then
          table.insert(extra.patterns, pattern)
        elseif entry.analyzer == "workbench" then
          project_pattern(pattern)
        end
      end
      for _, token_type in ipairs(entry.semanticTokenTypes or {}) do
        table.insert(extra.token_types, token_type)
      end
    end
  end
  -- A language left with no file name it may claim is not adopted.
  extras = vim.tbl_filter(function(extra)
    return #extra.extensions + #extra.filenames + #extra.patterns + #extra.project_patterns > 0
  end, extras)
  -- Keep the server's registry order for ties between identical selectors.
  return extras
end

--- Applies one answer: filetypes, token colours, and the client attached to the buffers of the new filetypes.
--- @param result table the `froglet/languages` answer
--- @param client vim.lsp.Client|nil the running client, attached to the new filetypes' buffers
--- @return table[] the languages added
function M.apply(result, client)
  local root = client and (client.root_dir or (client.config or {}).root_dir)
  if type(root) ~= "string" or root == "" then root = nil end
  -- froglet/languages combines all workspace folders without identifying each selector's owner.
  local single_root = root and #(client.workspace_folders or {}) <= 1
  local extras = vim.tbl_filter(function(extra)
    if not single_root then extra.project_patterns = {} end
    return #extra.project_patterns > 0
      or ((root or not adopted[extra.filetype]) and #extra.extensions + #extra.filenames + #extra.patterns > 0)
  end, M.extra_languages(result))
  if root then
    local selectors = {}
    for _, extra in ipairs(extras) do
      for _, selector in ipairs(extra.project_patterns) do
        selectors[selector] = selectors[selector] or extra.filetype
      end
    end
    register_project(root, client, selectors)
  end
  for _, extra in ipairs(extras) do
    if not adopted[extra.filetype] then table.insert(M.filetypes, extra.filetype) end
    adopted[extra.filetype] = extra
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
    if next(spec.extension) or next(spec.filename) or next(spec.pattern) then vim.filetype.add(spec) end
    for _, token_type in ipairs(extra.token_types) do
      M.link_token_type(token_type.id, token_type.superType)
    end
    if client then
      vim.api.nvim_create_autocmd("FileType", {
        group = vim.api.nvim_create_augroup("FrogletLanguage_" .. client.id .. "_" .. extra.filetype, { clear = true }),
        pattern = extra.filetype,
        callback = function(event)
          if call(client, "is_stopped") then return true end
          if root then
            local filetype, owner = project_language(vim.api.nvim_buf_get_name(event.buf))
            if owner ~= client or (filetype and filetype ~= extra.filetype) then return end
            if #extra.project_patterns > 0 and not filetype then return end
          end
          vim.lsp.buf_attach_client(event.buf, client.id)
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
