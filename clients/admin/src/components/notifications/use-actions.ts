import { toast } from "sonner"
import { markAllNotificationsRead, markNotificationRead } from "@/api/notifications"
import { useCommand } from "@/hooks/operations"
import { useLabels } from "@/lib/text"

export function useNotificationActions() {
  const text = useLabels("notifications")
  const read = useCommand(markNotificationRead, ["notifications"])
  const all = useCommand(markAllNotificationsRead, ["notifications"], result => {
    toast.success(text("toast.marked", { count: result.updated }))
  })
  return { read, all }
}
