import { forwardRef,type HTMLAttributes } from "react";
import * as Primitive from "@radix-ui/react-dialog";
import {useTranslation} from "react-i18next";
import { X } from "lucide-react";
import {cn} from "@/lib/cn";
export const Dialog = Primitive.Root;
export const DialogClose = Primitive.Close;
export const DialogPortal = Primitive.Portal;
export const DialogTrigger = Primitive.Trigger;
export const DialogTitle = Primitive.Title;
export const DialogDescription = Primitive.Description;
export const Sheet = Dialog;
export const SheetTrigger = DialogTrigger;
export const SheetClose = DialogClose;
export const DialogOverlay = forwardRef<HTMLDivElement,Primitive.DialogOverlayProps>(function DialogOverlay({className,...props},ref) {
  return <Primitive.Overlay ref={ref} className={cn("overlay",className)} {...props}/>;
});
type ContentProps = Primitive.DialogContentProps & {showClose?:boolean;side?:"left"|"right"|"start"|"end"|"top"|"bottom"};
const Content = forwardRef<HTMLDivElement,ContentProps>(function Content({className,showClose=true,side,children,...props},ref){
  const {i18n,t} = useTranslation();
  return <DialogPortal><DialogOverlay/>
    <Primitive.Content ref={ref} className={cn("dialog",side && ["sheet","sheet-"+side],className)} dir={i18n.dir()} {...props}>
      {children}
      {showClose && <DialogClose className="icon close" aria-label={t("close")}><X/></DialogClose>}
    </Primitive.Content>
  </DialogPortal>;
});
export const DialogContent = Content;
export const SheetContent = forwardRef<HTMLDivElement,ContentProps>(function SheetContent(props,ref){
  return <Content ref={ref} side="end" {...props}/>;
});
type Props = HTMLAttributes<HTMLDivElement>;
export function DialogHeader({className,...props}:Props){return <div className={cn("dialog-header",className)} {...props}/>;}
export function DialogBody({className,...props}:Props){return <div className={cn("stack",className)} {...props}/>;}
export function DialogFooter({className,...props}:Props){return <div className={cn("actions end",className)} {...props}/>;}
