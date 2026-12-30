-- Running and debugging Froglet from Neovim, through the Froglet CLI: the same layer VS Code and JetBrains use.
--
--   :FrogletRun [vm|il|native|native-dev|web]   runs the current file (or project.pad) in a terminal split.
--   nvim-dap, when installed: an adapter `froglet` (`frog debug`) and one configuration per backend. The VM one
--   debugs (breakpoints, stepping, variables); the IL, native and web ones run through frog without breakpoints, and
--   the adapter reports a native build as DAP progress (`require("dap").status()` shows it).
--
-- The terminal split is a real terminal, so frog's own loader shows a long native build (clang at -O2 can take a
-- minute) while you keep editing; the build goes on in its job, and a notification says when it ends.

local M = {}

M.backends = { "vm", "il", "native", "native-dev", "web" }

local function is_windows()
  return vim.fn.has("win32") == 1
end

local function exists(path)
  return vim.uv.fs_stat(path) ~= nil
end

local function is_manifest(path)
  local name = vim.fs.basename(path):lower()
  return name == "project.pad" or name == "froglet.fletproj" or name:match("%.fletproj$") ~= nil
end

--- The Froglet CLI, as a command prefix: vim.g.froglet_cli_path, then $FROGLET_CLI, then `frog` on the PATH, then
--- ~/.frog/bin. A build of Tools/FrogCli inside the folder is used only when
--- vim.g.froglet_cli_allow_repository_build is true: a folder you cloned could plant one (Docs/froglet/security.md).
--- @param start_path string
--- @return string[]|nil cmd, string|nil origin
function M.find_frog(start_path)
  local function command_for(path)
    if path:sub(-4) == ".dll" then
      return { "dotnet", path }
    end
    return { path }
  end
  if vim.g.froglet_cli_path and vim.g.froglet_cli_path ~= "" then
    return command_for(vim.g.froglet_cli_path), "vim.g.froglet_cli_path"
  end
  if vim.env.FROGLET_CLI and vim.env.FROGLET_CLI ~= "" then
    return command_for(vim.env.FROGLET_CLI), "$FROGLET_CLI"
  end
  local on_path = vim.fn.exepath("frog")
  if on_path ~= "" then
    return { on_path }, "PATH"
  end
  local home = vim.uv.os_homedir() or ""
  local installed = home .. "/.frog/bin/frog" .. (is_windows() and ".exe" or "")
  if exists(installed) then
    return { installed }, "~/.frog/bin"
  end
  if vim.g.froglet_cli_allow_repository_build then
    local sln = vim.fs.find("Froglet.sln", { upward = true, path = vim.fs.dirname(start_path) })[1]
    if sln then
      local root = vim.fs.dirname(sln)
      for _, configuration in ipairs({ "Release", "Debug" }) do
        local dll = root .. "/Tools/FrogCli/bin/" .. configuration .. "/net10.0/frog.dll"
        if exists(dll) then
          return { "dotnet", dll }, "repository build"
        end
      end
    end
  end
  return nil, nil
end

--- The words after `frog` for a backend, and the folder they run in. A project manifest runs from its folder without
--- a file, so frog runs its startup entry.
--- @param file string absolute path of a .flet file or a project manifest
--- @param backend string one of M.backends
--- @param program_args string[]|nil the program's own arguments
--- @return string[] args, string cwd
function M.arguments(file, backend, program_args)
  local cwd = vim.fs.dirname(file)
  local manifest = is_manifest(file)
  if backend == "web" then
    if manifest then
      error("The web build compiles one .flet file: run it on the startup file.", 0)
    end
    return { "build", "--target", "web", file }, cwd
  end
  local flags = {
    vm = { "--vm" },
    il = { "--il" },
    native = { "--native" },
    ["native-dev"] = { "--native", "--dev" },
  }
  local chosen = flags[backend]
  if not chosen then
    error(("Unknown backend '%s': %s."):format(backend, table.concat(M.backends, ", ")), 0)
  end
  local args = { "run" }
  if not manifest then
    table.insert(args, file)
  end
  vim.list_extend(args, chosen)
  if program_args and #program_args > 0 then
    table.insert(args, "--")
    vim.list_extend(args, program_args)
  end
  return args, cwd
end

--- Runs the current buffer's file on a backend in a terminal split.
--- @param backend string|nil one of M.backends, defaulting to native for a standalone CLI
--- @param program_args string[]|nil
function M.run(backend, program_args)
  local file = vim.api.nvim_buf_get_name(0)
  if file == "" or not (file:match("%.flet$") or is_manifest(file)) then
    vim.notify("Open a .flet file or a project.pad to run it.", vim.log.levels.ERROR)
    return
  end
  if vim.bo.modified then
    vim.cmd.write()
  end
  local frog = M.find_frog(file)
  if not frog then
    vim.notify("The Froglet CLI was not found: put frog on the PATH, set vim.g.froglet_cli_path or $FROGLET_CLI.",
      vim.log.levels.ERROR)
    return
  end
  if not backend or backend == "" then
    backend = frog[1] == "dotnet" and "vm" or "native"
  end
  local ok, args, cwd = pcall(M.arguments, file, backend, program_args)
  if not ok then
    vim.notify(args, vim.log.levels.ERROR)
    return
  end
  local command = vim.list_extend(vim.deepcopy(frog), args)
  vim.cmd("botright 15split")
  vim.cmd.enew()
  local label = ("frog %s · %s"):format(backend, vim.fs.basename(file))
  vim.fn.jobstart(command, {
    term = true,
    cwd = cwd,
    on_exit = function(_, code)
      vim.schedule(function()
        vim.notify(("%s exited with code %d"):format(label, code), code == 0 and vim.log.levels.INFO or vim.log.levels.WARN)
      end)
    end,
  })
  pcall(vim.api.nvim_buf_set_name, 0, label)
  vim.cmd.wincmd("p")
end

--- The nvim-dap configurations of the current file: the VM with the debugger, then the backends frog debug runs
--- through frog without it (Froglet.DebugAdapter/BackendRun.cs).
function M.dap_configurations()
  local program = "${file}"
  return {
    { type = "froglet", request = "launch", name = "Debug Froglet file (VM)", program = program, stopOnEntry = false },
    { type = "froglet", request = "launch", name = "Run Froglet file (IL)", program = program, backend = "il" },
    { type = "froglet", request = "launch", name = "Run Froglet file (native)", program = program, backend = "native",
      profile = "release" },
    { type = "froglet", request = "launch", name = "Run Froglet file (native, dev build)", program = program,
      backend = "native", profile = "dev" },
    { type = "froglet", request = "launch", name = "Build Froglet file (web)", program = program, backend = "web" },
  }
end

--- Registers the `froglet` adapter and the configurations with nvim-dap. Does nothing without nvim-dap.
--- @param dap table|nil the nvim-dap module; required when nil
--- @return boolean registered
function M.setup_dap(dap)
  if not dap then
    local ok, module = pcall(require, "dap")
    if not ok then
      return false
    end
    dap = module
  end
  dap.adapters.froglet = function(callback, config)
    local start = (config and config.program and config.program ~= "${file}") and config.program
      or vim.api.nvim_buf_get_name(0)
    local frog = M.find_frog(start ~= "" and start or vim.fn.getcwd() .. "/.")
    if not frog then
      vim.notify("The Froglet CLI was not found: put frog on the PATH, set vim.g.froglet_cli_path or $FROGLET_CLI.",
        vim.log.levels.ERROR)
      return
    end
    local args = vim.list_slice(frog, 2)
    table.insert(args, "debug")
    callback({ type = "executable", command = frog[1], args = args })
  end
  dap.configurations.froglet = M.dap_configurations()
  return true
end

--- Creates :FrogletRun.
function M.create_commands()
  vim.api.nvim_create_user_command("FrogletRun", function(command)
    local words = command.fargs
    local backend = table.remove(words, 1)
    M.run(backend, words)
  end, {
    nargs = "*",
    desc = "Run a file with native (default), native-dev or web. VM and IL require a legacy CLI.",
    complete = function(lead, line)
      if #vim.split(line, "%s+") > 2 then
        return {}
      end
      return vim.tbl_filter(function(backend)
        return backend:sub(1, #lead) == lead
      end, M.backends)
    end,
  })
end

return M
