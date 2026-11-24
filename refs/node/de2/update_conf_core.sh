#!/usr/bash
TIMEOUT_SEC=15
NODE_NAME="de2"
wget -6 -O /tmp/bird.conf https://delivery.leziblog.dn42/bird/bird.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
# Template conf
wget -6 -O /tmp/templates_eBGP_Border_Router.conf https://delivery.leziblog.dn42/bird/templates/eBGP_Border_Router.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/templates_iBGP_Border_Router.conf https://delivery.leziblog.dn42/bird/templates/iBGP_Border_Router.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
# conf.d folder
wget -6 -O /tmp/conf.d_64511_flags.conf https://delivery.leziblog.dn42/bird/conf.d/64511_flags.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_functions.conf https://delivery.leziblog.dn42/bird/conf.d/functions.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_dn42net.conf https://delivery.leziblog.dn42/bird/conf.d/dn42net.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_inet.conf https://delivery.leziblog.dn42/bird/conf.d/inet.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_route.table https://delivery.leziblog.dn42/bird/conf.d/route.table --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_rpki.conf https://delivery.leziblog.dn42/bird/conf.d/rpki.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_suspended_as.table https://delivery.leziblog.dn42/bird/conf.d/suspended_as.table --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_suspended_route.table https://delivery.leziblog.dn42/bird/conf.d/suspended_route.table --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_peer_mode.conf https://delivery.leziblog.dn42/bird/conf.d/peer_mode.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi


wget -6 -O /tmp/conf.d_dn42_filter.conf https://delivery.leziblog.dn42/bird/conf.d/dn42_filter.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_inet_filter.conf https://delivery.leziblog.dn42/bird/conf.d/inet_filter.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_ibgp_filter.conf https://delivery.leziblog.dn42/bird/conf.d/ibgp_filter.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_kernel.conf https://delivery.leziblog.dn42/bird/conf.d/kernel.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_static.conf https://delivery.leziblog.dn42/bird/conf.d/static.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi
wget -6 -O /tmp/conf.d_pipe.conf https://delivery.leziblog.dn42/bird/conf.d/pipe.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi


wget -6 -O /tmp/node_announced_route_v4.conf https://delivery.leziblog.dn42/bird/node/$NODE_NAME/announced_route_v4.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi

wget -6 -O /tmp/node_announced_route_v6.conf https://delivery.leziblog.dn42/bird/node/$NODE_NAME/announced_route_v6.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi

wget -6 -O /tmp/node_inet_announced_route_v4.conf https://delivery.leziblog.dn42/bird/node/$NODE_NAME/inet_announced_route_v4.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi

wget -6 -O /tmp/node_inet_announced_route_v6.conf https://delivery.leziblog.dn42/bird/node/$NODE_NAME/inet_announced_route_v6.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi

wget -6 -O /tmp/node_id.conf https://delivery.leziblog.dn42/bird/node/$NODE_NAME/id.conf --timeout=$TIMEOUT_SEC
if [ $? -ne 0 ]; then
    exit -1
fi

mv -f /tmp/bird.conf /etc/bird/bird.conf
mv -f /tmp/templates_eBGP_Border_Router.conf /etc/bird/templates/eBGP_Border_Router.conf
mv -f /tmp/templates_iBGP_Border_Router.conf /etc/bird/templates/iBGP_Border_Router.conf
mv -f /tmp/conf.d_64511_flags.conf /etc/bird/conf.d/64511_flags.conf
mv -f /tmp/conf.d_functions.conf /etc/bird/conf.d/functions.conf
mv -f /tmp/conf.d_dn42net.conf /etc/bird/conf.d/dn42net.conf
mv -f /tmp/conf.d_inet.conf /etc/bird/conf.d/inet.conf
mv -f /tmp/conf.d_route.table /etc/bird/conf.d/route.table
mv -f /tmp/conf.d_rpki.conf /etc/bird/conf.d/rpki.conf
mv -f /tmp/conf.d_suspended_as.table /etc/bird/conf.d/suspended_as.table
mv -f /tmp/conf.d_suspended_route.table /etc/bird/conf.d/suspended_route.table
mv -f /tmp/conf.d_peer_mode.conf /etc/bird/conf.d/peer_mode.conf
mv -f /tmp/conf.d_dn42_filter.conf /etc/bird/conf.d/dn42_filter.conf
mv -f /tmp/conf.d_inet_filter.conf /etc/bird/conf.d/inet_filter.conf
mv -f /tmp/conf.d_ibgp_filter.conf /etc/bird/conf.d/ibgp_filter.conf
mv -f /tmp/conf.d_kernel.conf /etc/bird/conf.d/kernel.conf
mv -f /tmp/conf.d_static.conf /etc/bird/conf.d/static.conf
mv -f /tmp/conf.d_pipe.conf /etc/bird/conf.d/pipe.conf

mv -f /tmp/node_id.conf /etc/bird/conf.d/local/id.conf
mv -f /tmp/node_announced_route_v4.conf /etc/bird/conf.d/local/announced_route_v4.conf
mv -f /tmp/node_announced_route_v6.conf /etc/bird/conf.d/local/announced_route_v6.conf
mv -f /tmp/node_inet_announced_route_v4.conf /etc/bird/conf.d/local/inet_announced_route_v4.conf
mv -f /tmp/node_inet_announced_route_v6.conf /etc/bird/conf.d/local/inet_announced_route_v6.conf

birdc c