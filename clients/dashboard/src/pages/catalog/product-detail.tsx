import {Link,useParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {getProductById,getBrandById,getCategoryById,type ProductDto} from "@/api/catalog";
import {useAccess} from "@/auth/use-auth";
import {sessionScope} from "@/auth/token-store";
import {useData} from "@/hooks/data";
import {formatNumber,formatTimestamp} from "@/lib/list-helpers";
import {EntityDetailBack} from "@/components/list";
import {Empty,Panel,Result} from "@/components/shared";
import {Badge} from "@/components/ui/badge";
import {MoneyAmount} from "@/components/ui/money-amount";
import {ProductImageManager} from "@/components/file/product-image-manager";
import {ProductActions} from "./product-actions";
function Details({product}:{product:ProductDto}) {
  const {t} = useTranslation("catalog");
  const can = useAccess();
  const brand = useData(["brands","item",product.brandId],()=>getBrandById(product.brandId),!!product.brandId && can("Catalog.Brands.View"));
  const category = useData(["categories","item",product.categoryId],()=>getCategoryById(product.categoryId),!!product.categoryId && can("Catalog.Categories.View"));
  return <>
    <div className="page-heading">
      <div><h1><bdi>{product.name}</bdi> <Badge variant={product.isActive?"success":"default"}>{t(product.isActive?"badge.active":"badge.hidden")}</Badge></h1>
        <p><bdi>{product.sku}</bdi>{" · "}{brand.data?.name ?
          <Link to={"/catalog/brands?search="+encodeURIComponent(brand.data.name)}>{brand.data.name}</Link> : product.brandId}{" · "}
          {category.data?.name ? <Link to={"/catalog/categories?search="+encodeURIComponent(category.data.name)}>{category.data.name}</Link> : product.categoryId}</p></div>
      <ProductActions product={product} detail/>
    </div>
    <div className="columns">
      <Panel title={t("detail.section.pricing")}><h2><MoneyAmount {...product.price}/></h2></Panel>
      <Panel title={t("detail.section.inventory")}><h2>{formatNumber(product.stock)} {t("detail.inventory.unitsOnHand")}</h2>
        {product.stock<=0 && <p className="danger">{t("detail.inventory.outOfStock")}</p>}</Panel>
      <Panel title={t("detail.section.description")}><p className="prose" dir="auto">{product.description || t("detail.description.empty")}</p></Panel>
      <Panel title={t("detail.section.identifiers")}><dl className="facts">
        {Object.entries({productId:product.id,sku:product.sku,slug:product.slug,brandId:product.brandId,categoryId:product.categoryId}).map(([key,value])=>
          <div className="fact" key={key}><dt>{t("detail.id."+key)}</dt><dd><bdi>{value}</bdi></dd></div>)}
      </dl></Panel>
    </div>
    <Panel title={t("detail.section.images")} body={t("detail.section.imagesDesc")}>
      <ProductImageManager productId={product.id} images={product.images ?? []} invalidateKey={[sessionScope(),"products","detail",product.id]}/>
    </Panel>
    <Panel title={t("detail.section.audit")}><dl className="facts">
      <dt>{t("detail.audit.created")}</dt><dd><bdi>{formatTimestamp(product.createdAtUtc)}</bdi></dd>
      <dt>{t("detail.audit.revised")}</dt><dd>{product.updatedAtUtc ? formatTimestamp(product.updatedAtUtc):t("detail.audit.never")}</dd>
    </dl></Panel>
  </>;
}
export function ProductDetailPage(){
  const {productId=""} = useParams();
  const {t} = useTranslation("catalog");
  const query = useData(["products","detail",productId],()=>getProductById(productId),!!productId);
  return <>
    <EntityDetailBack to="/catalog/products" label={t("detail.back")}/>
    <Result query={query} missing={<Empty title={t("detail.notFound.title")} body={t("detail.notFound.body")}/>}>
      {product=><Details key={productId} product={product}/>}</Result>
  </>;
}
