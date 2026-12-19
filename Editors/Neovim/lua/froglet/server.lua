-- How a plugin finds the Froglet language server, and what it does about versions.
--
-- This resolution order is the answer to the cross-cutting question in LSP_SERVER_PROMPT.md,
-- and it is deliberately the same for all three editors. Anything editor-specific here would
-- mean three different bug reports for the same problem.

local M = {}

--- Minimum server version this plugin was written against.
--- The server reports its version in `serverInfo`; a mismatch warns rather than refuses,
--- because a plugin refusing to start is far more annoying than one feature behaving oddly.
M.minimum_version = "0.1.0"

--- Where the server may be found, in decreasing order of authority.
---
--- 1. `vim.g.froglet_lsp_path`, or the `cmd` passed to setup — the user said so explicitly.
--- 2. `$FROGLET_LSP` — the user's environment.
--- 3. `froglet-lsp` on `$PATH` — an installed release, by its absolute path.
--- 4. A build inside the repository, found by walking up from the file. Development only, last so
---    that it can never silently shadow an installed server, and only when the user's own config
---    sets `vim.g.froglet_lsp_allow_repository_build = true`: a cloned folder can plant
---    `Tools/FrogletLanguageServer/bin/…/FrogletLanguageServer.dll` beside a `Froglet.sln`, and
---    opening a file there must not run it (Docs/froglet/security.md).
---
--- @param start_path string A path inside the project, used for step 4.
--- @return string[]|nil command, string|nil origin, string|nil refused a build found but not allowed
function M.resolve(start_path)
  if vim.g.froglet_lsp_path and vim.g.froglet_lsp_path ~= "" then
    return M.command_for(vim.g.froglet_lsp_path), "vim.g.froglet_lsp_path"
  end

  local from_env = vim.env.FROGLET_LSP
  if from_env and from_env ~= "" then
    return M.command_for(from_env), "$FROGLET_LSP"
  end

  local installed = M.find_on_path("froglet-lsp")
  if installed then
    return { installed, "--stdio" }, "$PATH"
  end

  local built = M.find_repository_build(start_path)
  if built then
    if vim.g.froglet_lsp_allow_repository_build == true then
      return { "dotnet", built, "--stdio" }, "repository build"
    end
    return nil, nil, built
  end

  return nil, nil
end

--- Looks for an executable on `$PATH`, in absolute folders only: an empty or relative entry would
--- be the current folder, which may be the one just opened (and `executable()` searches the current
--- folder on Windows).
--- @param name string
--- @return string|nil
function M.find_on_path(name)
  local windows = vim.fn.has("win32") == 1
  local separator = windows and ";" or ":"
  local suffixes = windows and { ".exe", ".cmd", "" } or { "" }
  for directory in string.gmatch(vim.env.PATH or "", "[^" .. separator .. "]+") do
    local absolute = directory:sub(1, 1) == "/" or directory:match("^%a:[/\\]") ~= nil
    if absolute then
      for _, suffix in ipairs(suffixes) do
        local candidate = directory .. (windows and "\\" or "/") .. name .. suffix
        if vim.fn.executable(candidate) == 1 then
          return candidate
        end
      end
    end
  end
  return nil
end

--- The folder the server is started in: the user's home, never the opened folder, whose files are
--- data (on Windows a process's current folder is searched for native libraries).
--- @return string
function M.working_directory()
  return (vim.uv or vim.loop).os_homedir()
end

--- Builds the command for a user-supplied path.
---
--- `dotnet build` does not produce a native launcher here, so the thing a user has in hand
--- after following the README is a `.dll`. Accepting both spellings costs one branch and
--- removes the most likely reason for "it says the server is not found" when it is right
--- there. A native `frog` runs as `frog lsp`: the server written in Froglet.
--- @param path string
--- @return string[]
function M.command_for(path)
  if path:sub(-4) == ".dll" then
    return { "dotnet", path, "--stdio" }
  end

  local name = (path:match("[^/\\]+$") or path):lower()
  if name == "frog" or name == "frog.exe" then
    -- Windows starts only a file whose name ends in .exe: `frog` there means the `frog.exe` beside it.
    if name == "frog" and vim.fn.has("win32") == 1 and vim.fn.filereadable(path .. ".exe") == 1 then
      path = path .. ".exe"
    end
    return { path, "lsp", "--stdio" }
  end

  return { path, "--stdio" }
end

--- Walks up from a path looking for a language server built in this repository.
--- @param start_path string
--- @return string|nil
function M.find_repository_build(start_path)
  local directory = vim.fn.fnamemodify(start_path, ":p:h")

  while directory and directory ~= "/" and directory ~= "" do
    if vim.fn.filereadable(directory .. "/Froglet.sln") == 1 then
      for _, configuration in ipairs({ "Debug", "Release" }) do
        local candidate = table.concat({
          directory,
          "Tools/FrogletLanguageServer/bin",
          configuration,
          "net10.0/FrogletLanguageServer.dll",
        }, "/")

        if vim.fn.filereadable(candidate) == 1 then
          return candidate
        end
      end

      return nil
    end

    local parent = vim.fn.fnamemodify(directory, ":h")
    if parent == directory then
      return nil
    end
    directory = parent
  end

  return nil
end

--- The project root for a Froglet file.
---
--- A Studio project (`*.frogproj`) is preferred over a Froglet one (`project.pad`, or its legacy name):
--- when both exist the Studio project is the outer one, and rooting there is what lets the
--- server see the scenes and assets that make its engine-aware features work.
--- @param start_path string
--- @return string|nil
function M.find_root(start_path)
  local found = vim.fs.find(function(name)
    return name:match("%.frogproj$") ~= nil
  end, { path = vim.fn.fnamemodify(start_path, ":p:h"), upward = true, type = "file" })[1]

  if found then
    return vim.fn.fnamemodify(found, ":h")
  end

  found = vim.fs.find({ "project.pad", "froglet.fletproj" }, {
    path = vim.fn.fnamemodify(start_path, ":p:h"),
    upward = true,
    type = "file",
  })[1]

  if found then
    return vim.fn.fnamemodify(found, ":h")
  end

  -- A loose .flet file is legitimate; its own directory is a perfectly good root.
  return vim.fn.fnamemodify(start_path, ":p:h")
end

--- Makes a contract the user does not own read-only: `readonly` and `nomodifiable`.
---
--- Which contracts those are is the server's decision (`froglet/contractAccess`): the first-party ones bundled
--- beside it, everything under a project's obj/Froglet, rendered copies, installed packages' contracts. A .fleti
--- that is a source file of the workspace stays editable. The plugin never decides from a path itself.
--- @param client vim.lsp.Client
--- @param bufnr integer
function M.protect_contract(client, bufnr)
  if not vim.api.nvim_buf_get_name(bufnr):match("%.fleti$") then
    return
  end

  local experimental = client.server_capabilities and client.server_capabilities.experimental
  if not (experimental and experimental.frogletContractAccess) then
    return
  end

  local function apply(err, result)
    local entry = not err and result and result.contracts and result.contracts[1]
    if not entry or not entry.readOnly or not vim.api.nvim_buf_is_valid(bufnr) then
      return
    end

    vim.bo[bufnr].readonly = true
    vim.bo[bufnr].modifiable = false
    vim.b[bufnr].froglet_contract_reason = entry.reason
  end

  local params = { uris = { vim.uri_from_bufnr(bufnr) } }
  if vim.fn.has("nvim-0.11") == 1 then
    client:request("froglet/contractAccess", params, apply, bufnr)
  else
    client.request("froglet/contractAccess", params, apply, bufnr)
  end
end

--- The root a buffer's server runs in.
---
--- A `.fleti` contract opened by go-to-definition usually lives outside the project — bundled beside the
--- server, or rendered into a temporary folder. Neovim would give it a second server rooted wherever it lies,
--- one that knows nothing of the project, so find-references from the contract came back from the wrong tree.
--- The contract joins the server of the buffer it was opened from instead (the alternate buffer), else any
--- running Froglet server; everything else is rooted by `find_root`.
--- @param bufnr integer
--- @return string
function M.root_for_buffer(bufnr)
  local path = vim.api.nvim_buf_get_name(bufnr)

  if path:match("%.fleti$") then
    local alternate = vim.fn.bufnr("#")
    local candidates = alternate > 0 and vim.lsp.get_clients({ bufnr = alternate }) or {}
    vim.list_extend(candidates, vim.lsp.get_clients())

    for _, client in ipairs(candidates) do
      if (client.name == "froglet_lsp" or client.name == "froglet-lsp") and client.root_dir then
        return client.root_dir
      end
    end
  end

  return M.find_root(path)
end

--- Compares two dotted version strings. Returns true when `actual` is at least `wanted`.
--- @param actual string|nil
--- @param wanted string
--- @return boolean
function M.at_least(actual, wanted)
  if not actual then
    return false
  end

  local function parts(version)
    local numbers = {}
    for number in tostring(version):gmatch("%d+") do
      table.insert(numbers, tonumber(number))
    end
    return numbers
  end

  local left, right = parts(actual), parts(wanted)
  for index = 1, math.max(#left, #right) do
    local a, b = left[index] or 0, right[index] or 0
    if a ~= b then
      return a > b
    end
  end

  return true
end

--- Warns once if the connected server is older than this plugin expects.
--- @param client vim.lsp.Client
function M.check_version(client)
  local info = client.server_info
  local version = info and info.version

  if not M.at_least(version, M.minimum_version) then
    vim.notify(
      ("froglet-lsp %s is older than the version %s this plugin expects. "):format(
        version or "of unknown version", M.minimum_version)
        .. "Some features may be missing.",
      vim.log.levels.WARN)
  end
end

return M
