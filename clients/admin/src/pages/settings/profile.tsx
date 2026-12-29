import { UserRound, ShieldCheck, ImageIcon } from "lucide-react"
import { toast } from "sonner"
import { getMyProfile, setProfileImage } from "@/api/users"
import { useGrants } from "@/auth/use-auth"
import { FilePermissions } from "@/lib/permissions"
import { Avatar } from "@/components/ui/avatar"
import { ImageInput } from "@/components/file/image-input"
import { Read } from "@/components/data"
import { Entry, Failure } from "@/components/controls"
import { SettingsSection } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { useRead, useCommand } from "@/hooks/operations"
import { useLabels } from "@/lib/text"

export function ProfileSettings() {
  const text = useLabels("settings")
  const can = useGrants()
  const profile = useRead("profile", "me", getMyProfile)
  const image = useCommand(setProfileImage, ["profile"], () => toast.success(text("profile.imageUpdated")))
  return <Read query={profile} failure={text("profile.loadError")} loading={text("profile.loading")}>
    {user => <>
      <SettingsSection icon={ImageIcon} title={text("profile.avatar.title")} description={text("profile.avatar.description")}>
        <fieldset disabled={image.isPending}>
          {can(FilePermissions.Upload) ? <ImageInput value={user.imageUrl ?? ""} ownerType="User" ownerId={user.id} shape="circle"
            allowedExtensions={["jpg", "jpeg", "png", "webp"]} onChange={value => image.mutate(value || null)} /> :
            <Avatar size="lg" name={user.userName} src={user.imageUrl} />}
        </fieldset>
        {image.error && <Failure label={text("profile.imageUpdateError")} error={image.error} />}
      </SettingsSection>
      <SettingsSection icon={UserRound} title={text("profile.identity.title")} description={text("profile.identity.description")}>
        <div className="two-col">
          <Entry readOnly label={text("profile.field.username")} dir="auto" value={user.userName ?? ""} />
          <Entry readOnly label={text("profile.field.displayName")} dir="auto"
            value={[user.firstName, user.lastName].filter(Boolean).join(" ") || text("profile.fallbackName")} />
          <Entry readOnly label={text("profile.field.email")} dir="ltr" value={user.email ?? ""} />
          <Entry readOnly label={text("profile.field.phone")} dir="ltr" value={user.phoneNumber ?? ""} />
        </div>
      </SettingsSection>
      <SettingsSection icon={ShieldCheck} title={text("profile.status.title")} description={text("profile.status.description")}>
        <div className="inline">
          <Badge variant={user.isActive ? "success" : "danger"}>{text(user.isActive ? "profile.badge.active" : "profile.badge.disabled")}</Badge>
          <Badge variant={user.emailConfirmed ? "success" : "warning"}>{text(user.emailConfirmed ? "profile.badge.emailConfirmed" : "profile.badge.emailPending")}</Badge>
          <Badge variant={user.twoFactorEnabled ? "success" : "muted"}>{text(user.twoFactorEnabled ? "profile.badge.twoFaEnabled" : "profile.badge.twoFaOff")}</Badge>
        </div>
      </SettingsSection>
    </>}
  </Read>
}
