import {useState} from "react";
import {useTranslation} from "react-i18next";
import {useNavigate} from "react-router-dom";
import {toast} from "sonner";
import {createProduct,updateProduct,deleteProduct,changeProductPrice,adjustProductStock,searchBrands,getCategoryTree,
  type ProductDto,type CategoryTreeNodeDto} from "@/api/catalog";
import {id} from "@/api/http";
import {useAccess} from "@/auth/use-auth";
import {useData,useAction} from "@/hooks/data";
import {currencyStep,defaultCurrency} from "@/lib/regional";
import {Modal,Confirm,Select} from "@/components/shared";
import {MoneyAmount} from "@/components/ui/money-amount";
import {Button} from "@/components/ui/button";

function flatten(items:CategoryTreeNodeDto[]):[string,string][] {
  return items.flatMap(row=>[[row.id,row.name] as [string,string],...flatten(row.children ?? [])]);
}
export function useChoices() {
  const can = useAccess();
  const brands = useData(["brands","choices"],async signal=>{
    const first = await searchBrands({pageSize:20,pageNumber:1,sortBy:"name",sortDir:"asc"});
    const rows = [...first.items];
    for(let page=2;page<=first.totalPages;page++){
      signal.throwIfAborted();
      rows.push(...(await searchBrands({pageSize:20,pageNumber:page,sortBy:"name",sortDir:"asc"})).items);
    }
    return rows;
  },can("Catalog.Brands.View"));
  const categories = useData(["categories","tree"],()=>getCategoryTree(),can("Catalog.Categories.View"));
  return {brands:brands.data?.map(row=>[row.id,row.name] as [string,string]) ?? [],categories:flatten(categories.data ?? [])};
}

export function ProductEditor({product,close}:{product?:ProductDto;close:()=>void}) {
  const {t} = useTranslation("catalog");
  const navigate = useNavigate();
  const action = useAction("products");
  const choices = useChoices();
  const [draft,update] = useState({
    name:product?.name ?? "",sku:product?.sku ?? "",description:product?.description ?? "",
    brandId:product?.brandId ?? "",categoryId:product?.categoryId ?? "",isActive:product?.isActive ?? true,
    priceCurrency:product?.price.currency ?? defaultCurrency(),priceAmount:"",stock:"0",
  });
  const valid = draft.name.trim() && draft.sku.trim() && draft.brandId && draft.categoryId &&
    (product || (/^[A-Z]{3}$/.test(draft.priceCurrency) && draft.priceAmount && Number(draft.priceAmount)>=0 &&
      Number.isInteger(Number(draft.stock)) && Number(draft.stock)>=0));
  return <Modal open title={t(product?"productEditor.editTitle":"productEditor.addTitle")} locked={action.pending} close={close}
    description={t(product?"productEditor.editDesc":"productEditor.addDesc",{name:product?.name})}>
    <form className="stack" onSubmit={event=>{
      event.preventDefault();
      if(!valid) return;
      const common={name:draft.name.trim(),description:draft.description.trim() || null,brandId:draft.brandId,categoryId:draft.categoryId};
      void action.run(()=>product ? updateProduct({...common,productId:product.id,isActive:draft.isActive}) :
        createProduct({...common,sku:draft.sku.trim(),priceAmount:Number(draft.priceAmount),priceCurrency:draft.priceCurrency,stock:Number(draft.stock)}),key=>{
        close();toast.success(t(product?"toast.productUpdated":"toast.productCreated"));
        if(!product && key)void navigate("/catalog/products/"+id(key));
      });
    }}>
      <div className="form-grid">
        <label className="field">{t("field.sku")}<input dir="ltr" value={draft.sku} required readOnly={!!product} placeholder={t("placeholder.sku")}
          onChange={e=>update({...draft,sku:e.target.value})}/><small>{t(product?"hint.skuFixed":"hint.skuNew")}</small></label>
        <label className="field">{t("field.name")}<input required value={draft.name} placeholder={t("placeholder.productName")} onChange={e=>update({...draft,name:e.target.value})}/></label>
        <Select required label={t("field.brand")} value={draft.brandId} options={choices.brands} onChange={brandId=>update({...draft,brandId})}/>
        <Select required label={t("field.category")} value={draft.categoryId} options={choices.categories} onChange={categoryId=>update({...draft,categoryId})}/>
      </div>
      <label className="field">{t("field.description")}<textarea value={draft.description} placeholder={t("placeholder.productDescription")}
        onChange={e=>update({...draft,description:e.target.value})}/></label>
      {product ? <label className="row"><input type="checkbox" checked={draft.isActive} onChange={e=>update({...draft,isActive:e.target.checked})}/>{t("visibility.active")}</label> :
        <div className="form-grid">
          <label className="field">{t("field.price")}<input type="number" min={0} step={currencyStep(draft.priceCurrency)} required value={draft.priceAmount}
            onChange={e=>update({...draft,priceAmount:e.target.value})}/></label>
          <label className="field">{t("field.currency")}<input pattern="[A-Z]{3}" maxLength={3} dir="ltr" required value={draft.priceCurrency}
            onChange={e=>update({...draft,priceCurrency:e.target.value.toUpperCase()})}/></label>
          <label className="field">{t("field.stock")}<input type="number" min={0} step={1} required value={draft.stock}
            onChange={e=>update({...draft,stock:e.target.value})}/></label>
        </div>}
      <div className="actions end"><Button variant="outline" onClick={close}>{t("action.cancel")}</Button>
        <Button type="submit" disabled={!valid || action.pending}>{t(product?"action.saveChanges":"action.addProduct")}</Button></div>
    </form>
  </Modal>;
}

export function ProductActions({product,detail=false}:{product:ProductDto;detail?:boolean}){
  const {t} = useTranslation("catalog");
  const can = useAccess();
  const navigate = useNavigate();
  const action = useAction("products","trash");
  const [modal,show] = useState<"price"|"stock"|"edit"|"remove">();
  const [value,change] = useState("");
  const [currency,setCurrency] = useState(product.price.currency);
  const close = ()=>{show(undefined);change("");setCurrency(product.price.currency);};
  const price = modal==="price";
  const stock = product.stock+Number(value);
  const valid = value!=="" && (price ? Number(value)>=0 && /^[A-Z]{3}$/.test(currency) :
    Number.isInteger(Number(value)) && Number(value)!==0 && stock>=0);
  return <>
    <div className="actions">
      {can("Catalog.Products.Update") && <>
        <Button variant="outline" size="sm" onClick={()=>show("edit")} aria-label={t("aria.editProduct",{name:product.name})}>{t("action.edit")}</Button>
        <Button variant="soft" size="sm" onClick={()=>show("price")}>{t("action.changePrice")}</Button>
      </>}
      {can("Catalog.Products.AdjustStock") && <Button variant="soft" size="sm" onClick={()=>show("stock")}>{t("action.adjustStock")}</Button>}
      {can("Catalog.Products.Delete") && <Button variant="ghost" size="sm" className="danger" onClick={()=>show("remove")}
        aria-label={t("aria.deleteProduct",{name:product.name})}>{t("action.delete")}</Button>}
    </div>
    {modal==="edit" && can("Catalog.Products.Update") && <ProductEditor product={product} close={close}/>}
    {modal==="remove" && can("Catalog.Products.Delete") && <Confirm title={t("delete.productTitle")} label={t("action.delete")} pending={action.pending} close={close}
      act={()=>void action.run(()=>deleteProduct(product.id),()=>{
        toast.success(t("toast.productDeleted"));close();if(detail)void navigate("/catalog/products",{replace:true});
      })}><strong>{product.name}</strong><p>{t("delete.productBody")}</p></Confirm>}
    {(price && can("Catalog.Products.Update") || modal==="stock" && can("Catalog.Products.AdjustStock")) && <Modal open title={t(price?"price.title":"stock.title")} description={product.name} close={close} locked={action.pending}>
      <form className="stack" onSubmit={event=>{
        event.preventDefault();if(!valid)return;
        void action.run(async()=>{
          if(price) await changeProductPrice({productId:product.id,amount:Number(value),currency});
          else await adjustProductStock({productId:product.id,delta:Number(value)});
        },()=>{toast.success(t(price?"toast.priceUpdated":"toast.stockAdjusted"));close();});
      }}>
        <div className="apart">{t(price?"price.was":"stock.current")}
          {price ? <MoneyAmount amount={product.price.amount} currency={product.price.currency}/>:<bdi>{product.stock}</bdi>}</div>
        <label className="field">{t(price?"field.newAmount":"stock.deltaLabel")}
          <input dir="ltr" type="number" value={value} required step={price ? currencyStep(currency):1} min={price?0:-product.stock} onChange={e=>change(e.target.value)}/></label>
        {price && <label className="field">{t("field.currency")}<input dir="ltr" required pattern="[A-Z]{3}" maxLength={3} value={currency}
          onChange={e=>setCurrency(e.target.value.toUpperCase())}/></label>}
        {valid && <div className="apart">{t(price?"price.becomes":"stock.becomes")}
          {price ? <MoneyAmount currency={currency} amount={Number(value)}/>:<bdi>{stock}</bdi>}</div>}
        <Button type="submit" disabled={!valid || action.pending}>{t(price?"action.changePrice":"action.adjustStock")}</Button>
      </form>
    </Modal>}
  </>;
}
