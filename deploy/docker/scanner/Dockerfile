# Debian 13 with the vendor's signature set, pinned for a reproducible review.
FROM clamav/clamav:1.5.5-debian@sha256:e5e9d956ed5e67841bb82c082f65ffd0057b15d70cbcf3a4524ce2f2ce8fd72e
COPY clamd.conf /etc/clamav/clamd.conf
COPY ready.sh /usr/local/bin/scanner-ready
USER clamav
RUN test -x /usr/sbin/clamd && test -x /usr/bin/clamdscan && test -r /etc/clamav/clamd.conf
HEALTHCHECK --interval=20s --timeout=8s --start-period=120s --retries=4 CMD ["/bin/sh", "/usr/local/bin/scanner-ready"]
ENTRYPOINT ["/usr/sbin/clamd"]
CMD ["--foreground=true", "--config-file=/etc/clamav/clamd.conf"]
