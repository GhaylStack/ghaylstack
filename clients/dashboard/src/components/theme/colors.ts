import {isArabic} from "@/lib/regional";
const arabic:Record<string,string> = {
  rose:"وردي",indigo:"نيلي",violet:"بنفسجي",sky:"سماوي",emerald:"زمردي",amber:"كهرماني",custom:"مخصص",
};
export const accentName = (item:{id:string;label:string}) => isArabic() ? arabic[item.id] : item.label;
