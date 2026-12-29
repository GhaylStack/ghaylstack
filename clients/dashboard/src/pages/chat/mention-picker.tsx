import type { UserDto } from "@/api/identity";

import {useTranslation} from "react-i18next";
import {Avatar} from "@/components/ui/avatar";
import {userName} from "@/lib/use-user-display";
export function MentionPicker({ candidates, highlight, onHighlight, onSelect, loading, className, }: {
    candidates: UserDto[];
    highlight: number;
    onHighlight: (index: number) => void;
    onSelect: (user: UserDto) => void;
    loading: boolean;
    className?: string;
}): import("react").JSX.Element {
  const {t} = useTranslation("chat");
  return <div className={"mention-picker "+(className||"")}>
    <strong>{t("mention.title")}</strong>
    {loading && <small role="status">{t("mention.searching")}</small>}
    <div id="mention-results" role="listbox" aria-label={t("mention.listboxAria")}>
      {candidates.map((user,index)=><button type="button" className="chat-person" key={user.id}
        id={"mention-"+index} role="option" aria-selected={highlight===index} tabIndex={-1}
        onMouseDown={e=>e.preventDefault()} onPointerMove={()=>onHighlight(index)} onClick={()=>onSelect(user)}>
        <Avatar size="sm" name={userName(user)} src={user.imageUrl}/>
        <bdi>{userName(user)}</bdi><small><bdi dir="ltr">@{user.userName}</bdi></small>
      </button>)}
    </div>
    <small>{t("mention.hint")}</small>
  </div>;
}
