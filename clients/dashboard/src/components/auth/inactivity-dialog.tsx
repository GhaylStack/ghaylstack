import {useTranslation} from "react-i18next";
import {Modal} from "../shared";
import {Button} from "../ui/button";
export function InactivityDialog({ open, secondsLeft, totalSeconds, onStay, onSignOut, }: {
    open: boolean;
    secondsLeft: number;
    totalSeconds: number;
    onStay: () => void;
    onSignOut: () => void;
}): import("react").JSX.Element {
  const {t} = useTranslation("auth");
  return <Modal open={open} locked title={t("inactivity.title")} close={onStay} description={t("inactivity.description")}>
    <strong role="timer">{secondsLeft} {t("inactivity.seconds")}</strong>
    <progress max={totalSeconds} value={secondsLeft} aria-label={t("inactivity.seconds")}/>
    <div className="actions"><Button onClick={onStay}>{t("inactivity.stay")}</Button>
    <Button variant="outline" onClick={onSignOut}>{t("inactivity.signOutNow")}</Button></div>
  </Modal>;
}
