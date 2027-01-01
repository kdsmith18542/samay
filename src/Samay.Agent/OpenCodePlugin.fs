namespace Samay.Agent

open System
open System.IO
open System.Text.Json

/// Installs the OpenCode plugin that adds past failures and workflows to prompts.
module OpenCodePlugin =

    let private marker = "// Samay recall plugin for OpenCode 2."

    let fileName = "samay-recall.js"

    /// Folder from which OpenCode loads plugins for every project.
    let defaultPluginsDir () : string =
        let variable name =
            match Environment.GetEnvironmentVariable name with
            | null | "" -> None
            | value -> Some value
        let config =
            match variable "OPENCODE_CONFIG_DIR", variable "XDG_CONFIG_HOME" with
            | Some dir, _ -> dir
            | None, Some dir -> Path.Combine(dir, "opencode")
            | None, None -> Path.Combine(Environment.GetFolderPath Environment.SpecialFolder.UserProfile, ".config", "opencode")
        Path.Combine(config, "plugins")

    /// The plugin's source. `program` is the samay program it runs.
    let source (program: string) : string =
        let template = """// Samay recall plugin for OpenCode 2. Written by "samay hook install opencode", which replaces this file.
import { spawn } from "node:child_process"

const SAMAY = __PROGRAM__
const TIME_LIMIT_MS = 3000

// Past notes that fit the prompt, or "" when nothing fits, samay fails or it takes too long.
function recall(prompt, directory) {
  return new Promise((resolve) => {
    let output = ""
    let child
    let timer
    const finish = (text) => {
      clearTimeout(timer)
      resolve(text)
    }
    try {
      child = spawn(SAMAY, ["recall", "--project", directory], {
        cwd: directory,
        stdio: ["pipe", "pipe", "ignore"],
        windowsHide: true,
      })
    } catch {
      return finish("")
    }
    timer = setTimeout(() => {
      child.kill()
      finish("")
    }, TIME_LIMIT_MS)
    child.on("error", () => finish(""))
    child.on("close", (code) => finish(code === 0 ? output.trim() : ""))
    child.stdout.setEncoding("utf8")
    child.stdout.on("data", (chunk) => (output += chunk))
    child.stdin.on("error", () => {})
    child.stdin.end(prompt)
  })
}

export default {
  id: "samay.recall",
  async setup(ctx) {
    // The notes are kept in the message's metadata, so the prompt stays as it was typed.
    await ctx.session.hook("prompt", async (event) => {
      try {
        const notes = await recall(event.prompt.text, ctx.location.directory)
        if (notes) event.metadata = { ...event.metadata, samayRecall: notes }
      } catch {}
    })
    await ctx.session.hook("context", (event) => {
      try {
        event.messages = event.messages.map((message) => {
          const notes = message.role === "user" && message.metadata?.samayRecall
          return typeof notes === "string"
            ? { ...message, content: [...message.content, { type: "text", text: "\n\n" + notes }] }
            : message
        })
      } catch {}
    })
  },
}
"""
        template.Replace("\r\n", "\n").Replace("__PROGRAM__", JsonSerializer.Serialize program)

    let private isOurs (path: string) = (File.ReadAllText path).StartsWith(marker, StringComparison.Ordinal)

    /// True when the plugin is in the folder.
    let isInstalled (pluginsDir: string) : bool =
        try
            let path = Path.Combine(pluginsDir, fileName)
            File.Exists path && isOurs path
        with _ -> false

    /// Write the plugin. Returns Ok true when the file changed, Ok false when it was already up to date.
    let install (pluginsDir: string) (program: string) : Result<bool, string> =
        try
            let path = Path.Combine(pluginsDir, fileName)
            let text = source program
            if File.Exists path && not (isOurs path) then
                Error (sprintf "%s exists and wasn't written by samay" path)
            elif File.Exists path && File.ReadAllText path = text then Ok false
            else
                Directory.CreateDirectory pluginsDir |> ignore
                File.WriteAllText(path, text)
                Ok true
        with ex -> Error ex.Message

    /// Delete the plugin. Returns Ok true when it was there, Ok false otherwise.
    let uninstall (pluginsDir: string) : Result<bool, string> =
        try
            let path = Path.Combine(pluginsDir, fileName)
            if not (File.Exists path) then Ok false
            elif not (isOurs path) then Error (sprintf "%s wasn't written by samay" path)
            else
                File.Delete path
                Ok true
        with ex -> Error ex.Message
