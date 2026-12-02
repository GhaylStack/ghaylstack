# Keep each service at its tested upstream version and use only its own signed OS repositories.
FROM valkey/valkey:9.1.3 AS valkey-debian
RUN apt-get update && apt-get install -y --only-upgrade --no-install-recommends apt libapt-pkg7.0 libzstd1 zlib1g && rm -rf /var/lib/apt/lists/*

FROM valkey/valkey:9.1.3-alpine AS valkey-alpine
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client openssl

FROM rustfs/rustfs:1.0.4 AS rustfs
USER root
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client
USER rustfs

FROM axllent/mailpit:v1.33.0 AS mailpit
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client

FROM amazon/aws-cli:2.39.3 AS aws-cli
# AL2023 images are locked to the snapshot used to build the parent.
# Resolve the named security fixes within the same AL2023 release family.
RUN yum -y --releasever=latest update glibc glibc-common glibc-minimal-langpack python3-rpm rpm rpm-build-libs rpm-libs rpm-sign-libs sqlite-libs && yum clean all

FROM dpage/pgadmin4:9.19.0 AS pgadmin
USER root
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client krb5-libs
USER 5050

FROM redis/redisinsight:3.10.2 AS redis-insight
USER root
RUN apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 ssl_client
USER node
