/** Wire fields of a successful page from /api/v1. */
type PageSchemaV1 = {
  /** True when the returned page number is below the total page count. */
  hasNext: "flag";
  /** True when the returned page number exceeds one. */
  hasPrevious: "flag";
  /** Ordered records on this page. The array can be empty. */
  items: "records";
  /** One-based page number returned by the server. */
  pageNumber: "int32";
  /** Positive page capacity in effect for this response. */
  pageSize: "int32";
  /**
   * Nonnegative count of all matching rows within the authorized scope.
   * JavaScript numbers can lose integer precision above 9,007,199,254,740,991.
   */
  totalCount: "int64";
  /** Number of pages in the authorized result, including zero for no matches. */
  totalPages: "int32";
};

/** Both signed integer widths travel as JSON numbers. */
type PageFieldTypes<Item> = {
  flag: boolean;
  records: Item[];
  int32: number;
  int64: number;
};

/** Use the server's metadata even when the current page has no records. */
export type PagedResponse<Item> = {
  [Key in keyof PageSchemaV1]: PageFieldTypes<Item>[PageSchemaV1[Key]];
};
