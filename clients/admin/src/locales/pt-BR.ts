const modules = import.meta.glob<Record<string, string>>("./pt-BR/*.json", { eager: true, import: "default" })

export default Object.fromEntries(Object.entries(modules).map(([path, catalog]) => [
  path.slice(path.lastIndexOf("/") + 1, -5), catalog,
]))
