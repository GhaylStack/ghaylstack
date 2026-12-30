// Run from the repository root with node --test clients/admin/checks/runtime-config.test.mjs.
// Both images ship POSIX sh and GNU envsubst. No network, containers or npm packages are used.
import assert from "node:assert/strict"
import { spawnSync } from "node:child_process"
import { existsSync, mkdtempSync, readFileSync, rmdirSync, unlinkSync, writeFileSync } from "node:fs"
import { tmpdir } from "node:os"
import { join } from "node:path"
import test from "node:test"

function container(t, app) {
  const directory = mkdtempSync(join(tmpdir(), "client-config-"))
  const input = join(directory, "config.json.template")
  const output = join(directory, "config.json")
  t.after(() => {
    for (const file of [input, output]) if (existsSync(file)) unlinkSync(file)
    rmdirSync(directory)
  })
  const docker = new URL("../../" + app + "/docker/", import.meta.url)
  const template = readFileSync(new URL("config.json.template", docker), "utf8")
  writeFileSync(input, template)
  // Redirect only the two container paths and capture the server arguments.
  let script = readFileSync(new URL("docker-entrypoint.sh", docker), "utf8")
  for (const [source, target] of [
    ["/etc/ghayl/config.json.template", "./config.json.template"],
    ["/usr/share/nginx/html/config.json", "./config.json"],
    ["exec nginx ", "exec printf '%s\\n' "],
  ]) {
    assert.ok(script.includes(source))
    script = script.replaceAll(source, target)
  }

  function start(settings) {
    const result = spawnSync("sh", ["-s"], {
      cwd: directory, input: script, encoding: "utf8", windowsHide: true, timeout: 10000,
      // Git for Windows otherwise rewrites relative API origins into local paths.
      env: { PATH: process.env.PATH, MSYS2_ENV_CONV_EXCL: "GHAYL_", ...settings },
    })
    assert.ifError(result.error)
    return result
  }

  return {
    render(settings) {
      const { status, stdout, stderr } = start(settings)
      assert.equal(status, 0, stderr)
      assert.equal(stdout.trim(), "-g\ndaemon off;")
      return JSON.parse(readFileSync(output, "utf8"))
    },
    reject(settings, reason) {
      const { status, stdout, stderr } = start(settings)
      assert.notEqual(status, 0)
      assert.equal(stdout, "")
      assert.ok(stderr.includes(reason), stderr)
      assert.equal(existsSync(output), false)
      assert.ok(!stderr.includes("private-value"))
    },
    mount(text) { writeFileSync(input, text) },
    original() { assert.equal(readFileSync(input, "utf8"), template) },
  }
}

for (const app of ["admin", "dashboard"]) {
  const admin = app === "admin"
  const apiBase = "https://api.example.invalid/service"
  const dashboardUrl = "https://dashboard.example.invalid"
  const required = { GHAYL_API_URL: apiBase, ...(admin && { GHAYL_DASHBOARD_URL: dashboardUrl }) }

  test(app + " renders defaults and re-reads public settings on restart", t => {
    const image = container(t, app)
    const defaults = {
      apiBase, ...(admin && { dashboardUrl }), defaultTenant: "root", defaultLanguage: "en-US",
      inactivityIdleMs: admin ? 600000 : 1200000, inactivityWarningMs: 60000,
    }
    assert.deepEqual(image.render(required), defaults)
    assert.deepEqual(image.render({
      ...required, GHAYL_DEFAULT_TENANT: "", GHAYL_DEFAULT_LANGUAGE: "",
      GHAYL_INACTIVITY_IDLE_MS: "", GHAYL_INACTIVITY_WARNING_MS: "",
    }), defaults)
    for (const language of ["ar", "ar-OM", "EN-GB"]) {
      assert.deepEqual(image.render({
        ...required, GHAYL_DEFAULT_LANGUAGE: language, GHAYL_DEFAULT_TENANT: "chosen",
        GHAYL_INACTIVITY_IDLE_MS: "300000", GHAYL_INACTIVITY_WARNING_MS: "30000",
      }), {
        ...defaults, defaultLanguage: language, defaultTenant: "chosen",
        inactivityIdleMs: 300000, inactivityWarningMs: 30000,
      })
    }
    image.original()
  })

  test(app + " rejects missing, malformed and ambiguous settings before nginx starts", t => {
    const image = container(t, app)
    for (const key of Object.keys(required)) {
      const settings = { ...required, OTHER_API_URL: apiBase, OTHER_DASHBOARD_URL: dashboardUrl }
      delete settings[key]
      image.reject(settings, key + " is required")
      image.reject({ ...settings, [key]: "" }, key + " is required")
      image.reject({ ...settings, [key]: "   " }, key + " cannot contain whitespace")
      image.reject({ ...required, [key]: apiBase + "/a b" }, key + " cannot contain whitespace")
      image.reject({ ...required, [key]: 'private-value"' }, key)
    }
    for (const name of ["GHAYL_INACTIVITY_IDLE_MS", "GHAYL_INACTIVITY_WARNING_MS"]) {
      for (const value of ["0", "007", "-1", "3.5", "4 5", "x"]) {
        image.reject({ ...required, [name]: value }, name + " must be a positive integer")
      }
    }
    for (const tag of ["fr", "ar--OM", "en-US\nar", "ar-123456789"]) {
      image.reject({ ...required, GHAYL_DEFAULT_LANGUAGE: tag }, "GHAYL_DEFAULT_LANGUAGE")
    }
    for (const tenant of ['private-value"', "line\nbreak", "a\\b"]) {
      image.reject({ ...required, GHAYL_DEFAULT_TENANT: tenant }, "GHAYL_DEFAULT_TENANT")
    }
  })

  test(app + " permits static extensions and excludes non-public template variables", t => {
    const image = container(t, app)
    const settings = { ...required, PRIVATE_TEST: "private-value", GHAYL_OTHER: "private-value" }
    for (const name of ["PRIVATE_TEST", "GHAYL_OTHER", ...(!admin ? ["GHAYL_DASHBOARD_URL"] : [])]) {
      image.mount('{"apiBase":"${' + name + '}"}')
      image.reject(settings, "Unsupported runtime configuration placeholder")
    }
    image.mount('{"apiBase":"${GHAYL_API_URL:-unset}"}')
    image.reject(settings, "Unsupported runtime configuration placeholder")
    image.mount('{"apiBase":"$GHAYL_API_URL","regional":{"defaultCurrency":"OMR"}}')
    assert.deepEqual(image.render({ ...settings, GHAYL_API_URL: "/api/$PRIVATE_TEST" }),
      { apiBase: "/api/$PRIVATE_TEST", regional: { defaultCurrency: "OMR" } })
  })
}
