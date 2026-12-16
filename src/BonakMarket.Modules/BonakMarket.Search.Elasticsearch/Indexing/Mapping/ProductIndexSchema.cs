using System;
using System.Text.Json.Nodes;

namespace BonakMarket.Search.Elasticsearch.Indexing.Mapping;

// One schema definition for rebuild and deployment. Names match the source document explicitly.
internal static class ProductIndexSchema
{
    internal const int Version = 1;
    internal const string TextAnalyzer = "bonak_text";
    internal const string PrefixAnalyzer = "bonak_prefix";
    internal const string DescriptionAnalyzer = "bonak_description";
    internal const string StemmedAnalyzer = "bonak_stemmed";

    internal static string CreateJson(int shards = 1, int replicas = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(shards, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(shards, 16);
        ArgumentOutOfRangeException.ThrowIfNegative(replicas);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(replicas, 3);

        var schema = JsonNode.Parse(Definition);
        var settings = schema["settings"].AsObject();
        settings["number_of_shards"] = shards;
        settings["number_of_replicas"] = replicas;
        return schema.ToJsonString();
    }

    private const string Definition = """
        {
          "settings": {
            "number_of_shards": 1,
            "number_of_replicas": 0,
            "max_ngram_diff": 18,
            "analysis": {
              "char_filter": {
                "bonak_joiners": {
                  "type": "mapping",
                  "mappings": [
                    "\\u200C => \\u0020",
                    "\\u200D => \\u0020",
                    "\\u200B => \\u0020",
                    "\\u00A0 => \\u0020"
                  ]
                }
              },
              "filter": {
                "bonak_edge": {
                  "type": "edge_ngram",
                  "min_gram": 2,
                  "max_gram": 20
                },
                "bonak_persian_stem": {
                  "type": "stemmer",
                  "language": "persian"
                }
              },
              "analyzer": {
                "bonak_text": {
                  "type": "custom",
                  "char_filter": [
                    "bonak_joiners"
                  ],
                  "tokenizer": "standard",
                  "filter": [
                    "lowercase",
                    "decimal_digit",
                    "arabic_normalization",
                    "persian_normalization"
                  ]
                },
                "bonak_prefix": {
                  "type": "custom",
                  "char_filter": [
                    "bonak_joiners"
                  ],
                  "tokenizer": "standard",
                  "filter": [
                    "lowercase",
                    "decimal_digit",
                    "arabic_normalization",
                    "persian_normalization",
                    "bonak_edge"
                  ]
                },
                "bonak_description": {
                  "type": "custom",
                  "char_filter": [
                    "html_strip",
                    "bonak_joiners"
                  ],
                  "tokenizer": "standard",
                  "filter": [
                    "lowercase",
                    "decimal_digit",
                    "arabic_normalization",
                    "persian_normalization"
                  ]
                },
                "bonak_stemmed": {
                  "type": "custom",
                  "char_filter": [
                    "bonak_joiners"
                  ],
                  "tokenizer": "standard",
                  "filter": [
                    "lowercase",
                    "decimal_digit",
                    "arabic_normalization",
                    "persian_normalization",
                    "bonak_persian_stem"
                  ]
                }
              }
            }
          },
          "mappings": {
            "dynamic": "strict",
            "_meta": {
              "schemaVersion": 1
            },
            "properties": {
              "productId": {
                "type": "integer"
              },
              "languageId": {
                "type": "integer"
              },
              "name": {
                "type": "text",
                "analyzer": "bonak_text",
                "fields": {
                  "prefix": {
                    "type": "text",
                    "analyzer": "bonak_prefix",
                    "search_analyzer": "bonak_text"
                  },
                  "stemmed": {
                    "type": "text",
                    "analyzer": "bonak_stemmed"
                  }
                }
              },
              "normalizedName": {
                "type": "keyword",
                "ignore_above": 4096
              },
              "sku": {
                "type": "keyword",
                "ignore_above": 4096
              },
              "gtin": {
                "type": "keyword",
                "ignore_above": 4096
              },
              "mpn": {
                "type": "keyword",
                "ignore_above": 4096
              },
              "shortDescription": {
                "type": "text",
                "analyzer": "bonak_description"
              },
              "keywords": {
                "type": "text",
                "analyzer": "bonak_text"
              },
              "brandIds": {
                "type": "integer"
              },
              "categoryIds": {
                "type": "integer"
              },
              "storeIds": {
                "type": "integer"
              },
              "limitedToStores": {
                "type": "boolean"
              },
              "subjectToAcl": {
                "type": "boolean"
              },
              "published": {
                "type": "boolean"
              },
              "deleted": {
                "type": "boolean"
              },
              "visibility": {
                "type": "integer"
              },
              "updatedVersion": {
                "type": "long"
              }
            }
          }
        }
        """;
}
