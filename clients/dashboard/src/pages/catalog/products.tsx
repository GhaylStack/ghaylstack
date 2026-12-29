import {useState} from "react";
import {Link,useSearchParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {Package,Plus} from "lucide-react";
import {searchProducts,type SearchProductsParams} from "@/api/catalog";
import {id} from "@/api/http";
import {useAccess} from "@/auth/use-auth";
import {useData,useDebounced,useFilters} from "@/hooks/data";
import {formatNumber} from "@/lib/list-helpers";
import {httpAsset} from "@/lib/branding-assets";
import {EntityPageHeader,EntitySearch} from "@/components/list";
import {Empty,Pager,Result,Select} from "@/components/shared";
import {Button} from "@/components/ui/button";
import {MoneyAmount} from "@/components/ui/money-amount";
import {Badge} from "@/components/ui/badge";
import {ProductEditor,ProductActions,useChoices} from "./product-actions";
export function ProductsPage() {
  const can = useAccess();
  const {t} = useTranslation("catalog");
  const [params,setParams] = useSearchParams();
  const [creating,open] = useState(false);
  const {filters,change,reset,page,setPage} = useFilters<SearchProductsParams>({sortBy:"name",sortDir:"asc"});
  const search = useDebounced(filters.search);
  const query = {...filters,search,pageNumber:page,pageSize:20};
  const products = useData(["products","list",query],()=>searchProducts(query));
  const {brands,categories} = useChoices();
  return <>
    <EntityPageHeader icon={Package} title={t("products.title")} description={t("products.description")}>
      {can("Catalog.Products.Create") && <Button onClick={()=>open(true)}><Plus/>{t("action.newProduct")}</Button>}
    </EntityPageHeader>
    <div className="filters">
      <EntitySearch value={filters.search ?? ""} onChange={search=>change({search})} placeholder={t("products.searchPlaceholder")}/>
      {can("Catalog.Brands.View") && <Select label={t("filter.brand")} options={brands} value={filters.brandId} onChange={brandId=>change({brandId})}/>}
      {can("Catalog.Categories.View") && <Select label={t("filter.category")} options={categories} value={filters.categoryId} onChange={categoryId=>change({categoryId})}/>}
      <Select label={t("filter.activeLabel")} options={[["true",t("filter.active")],["false",t("filter.hidden")]]} value={filters.isActive?.toString()}
        onChange={value=>change({isActive:value?value==="true":null})}/>
      <Button variant="ghost" onClick={reset}>{t("action.clearFilters")}</Button>
    </div>
    <div className="apart"><strong>{t("products.count",{count:products.data?.totalCount ?? 0})}</strong>
      <div className="actions">{["name","price","stock"].map(sortBy=><Button key={sortBy} variant={filters.sortBy===sortBy?"soft":"ghost"}
        onClick={()=>change({sortBy,sortDir:filters.sortBy===sortBy && filters.sortDir==="asc"?"desc":"asc"})}>
        {t("field."+sortBy)} {filters.sortBy===sortBy && (filters.sortDir==="asc"?"↑":"↓")}</Button>)}</div>
    </div>
    <Result query={products}>{data=><>
      {data.items.length ? <div className="panel flush">{data.items.map(product=><article className="record product" key={product.id}>
        <div className="row product-info">
          {httpAsset(product.thumbnailUrl) && <img src={httpAsset(product.thumbnailUrl)?.href} width={58} height={58} alt="" referrerPolicy="no-referrer"/>}
          <div className="vertical">
            <Link to={"/catalog/products/"+id(product.id)} aria-label={t("aria.openProduct",{name:product.name})}><bdi>{product.name}</bdi></Link>
            <small><bdi>{product.sku}</bdi>{" · "}{brands.find(item=>item[0]===product.brandId)?.[1]}
              {" · "}{categories.find(item=>item[0]===product.categoryId)?.[1]}</small>
          </div>
        </div>
        <Badge variant={product.isActive?"success":"default"}>{t(product.isActive?"badge.active":"badge.hidden")}</Badge>
        <div className="vertical"><MoneyAmount {...product.price}/><small>{t("field.stock")} {formatNumber(product.stock)}</small></div>
        <ProductActions product={product}/>
      </article>)}</div> : <Empty title={t(search?"empty.products.searchTitle":"empty.products.title")}
        body={t(search?"empty.products.searchBodyTerm":"empty.products.body",{term:search})}/>}
      <Pager page={page} total={data.totalCount} change={setPage}/>
    </>}</Result>
    {can("Catalog.Products.Create") && (creating || params.has("create")) && <ProductEditor close={()=>{open(false);if(params.has("create"))setParams({},{replace:true});}}/>}
  </>;
}
