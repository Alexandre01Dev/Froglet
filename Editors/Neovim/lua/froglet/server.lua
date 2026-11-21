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
--- 2. `$FROGLET_LSP` — how a project pins a version for everyone working on it.
--- 3. `froglet-lsp` on `$PATH` — an installed release.
--- 4. A build inside the repository, found by walking up from the file. Development only,
---    and last so that it can never silently shadow an installed server.
---
--- @param start_path string A path inside the project, used for step 4.
--- @return string[]|nil command, string|nil origin
function M.resolve(start_path)
  if vim.g.froglet_lsp_path and vim.g.froglet_lsp_path ~= "" then
    return M.command_for(vim.g.froglet_lsp_path), "vim.g.froglet_lsp_path"
  end

  local from_env = vim.env.FROGLET_LSP
  if from_env and from_env ~= "" then
    return M.command_for(from_env), "$FROGLET_LSP"
  end

  if vim.fn.executable("froglet-lsp") == 1 then
    return { "froglet-lsp", "--stdio" }, "$PATH"
  end

  local built = M.find_repository_build(start_path)
  if built then
    return { "dotnet", built, "--stdio" }, "dépôt (développement)"
  end

  return nil, nil
end

--- Builds the command for a user-supplied path.
---
--- `dotnet build` does not produce a native launcher here, so the thing a user has in hand
--- after following the README is a `.dll`. Accepting both spellings costs one branch and
--- removes the most likely reason for "it says the server is not found" when it is right
--- there.
--- @param path string
--- @return string[]
function M.command_for(path)
  if path:sub(-4) == ".dll" then
    return { "dotnet", path, "--stdio" }
  end

  return { path, "--stdio" }
end

--- Walks up from a path looking for a language server built in this repository.
--- @param start_path string
--- @return string|nil
function M.find_repository_build(start_path)
  local directory = vim.fn.fnamemodify(start_path, ":p:h")

  while directory and directory ~= "/" and directory ~= "" do
    if vim.fn.filereadable(directory .. "/FrogEngine.sln") == 1 then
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
--- A Studio project (`*.frogproj`) is preferred over a Froglet one (`froglet.fletproj`):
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

  found = vim.fs.find({ "froglet.fletproj" }, {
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
      ("froglet-lsp %s est plus ancien que la version %s attendue par ce greffon. "):format(
        version or "de version inconnue", M.minimum_version)
        .. "Certaines fonctions peuvent manquer.",
      vim.log.levels.WARN)
  end
end

return M
